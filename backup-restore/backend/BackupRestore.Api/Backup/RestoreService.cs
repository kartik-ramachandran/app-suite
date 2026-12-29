using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using BackupRestore.Api.Services;

namespace BackupRestore.Api.Backup;

public sealed record StagedApp(string Slug, string Title, int FileCount, long Bytes, bool ExistsHere, bool Running, string? RunningReason);
public sealed record StagedRestore(string Id, DateTime StagedAt, DateTime BackupCreatedAt, string BackupMachine, string AppVersion,
    IReadOnlyList<StagedApp> Apps, IReadOnlyList<string> Notes);
public sealed record AppRestoreResult(string Slug, string Title, bool Restored, string? Message);
public sealed record RollbackInfo(string Name, DateTime CreatedAt, string Reason, IReadOnlyList<string> Apps, long Bytes);

/// <summary>Thrown when apps must be stopped in Atrium before their folders can be replaced.</summary>
public sealed class AppsRunningException : Exception
{
    public AppsRunningException(IReadOnlyList<StagedApp> running) : base("Some apps are running.") => Running = running;
    public IReadOnlyList<StagedApp> Running { get; }
}

/// <summary>
/// Restore, in two steps.
///
/// 1. Stage: the uploaded file is decrypted (a wrong passphrase or any altered
///    byte is refused), every file is checked against the manifest's size and
///    SHA-256, paths are checked to stay inside apps/&lt;slug&gt;/, and every
///    database passes SQLite's quick_check. Nothing live is touched. The result
///    waits in this app's own folder (restore-staging) for an hour.
/// 2. Apply, for the apps the person chose: each must be stopped (its ports
///    don't answer and its database isn't held open). Its live folder is moved
///    to rollbacks/&lt;time&gt;/&lt;slug&gt; and the staged copy moved into its place;
///    if the second move fails the first is undone. A rollback copy can be put
///    back the same way (<see cref="UndoAsync"/>) or deleted.
/// </summary>
public sealed class RestoreService
{
    public const string ConfirmWord = "REPLACE";
    private static readonly TimeSpan StageLifetime = TimeSpan.FromHours(1);
    private const string StageInfoFile = "stage.json";
    private const string RollbackInfoFile = "rollback.json";

    private readonly AtriumData _data;
    private readonly AppActivity _activity;
    private readonly ILogger<RestoreService> _logger;
    private readonly long _maxExtractedBytes;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public RestoreService(AtriumData data, AppActivity activity, IConfiguration config, ILogger<RestoreService> logger)
    {
        _data = data;
        _activity = activity;
        _logger = logger;
        _maxExtractedBytes = config.GetValue("Backup:MaxRestoreBytes", 64L * 1024 * 1024 * 1024);
    }

    private sealed record StageInfo(string Id, DateTime StagedAt, BackupManifest Manifest);

    // ── Stage ──────────────────────────────────────────────────────────────

    public async Task<StagedRestore> StageAsync(Stream backup, string passphrase, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(passphrase)) throw new UserFacingException("Enter the backup's passphrase.");
        if (!_data.DataRootFound) throw new UserFacingException("Atrium's data folder wasn't found. Open this app from Atrium.");
        await Gate.WaitAsync(ct);
        try
        {
            ClearStaging();
            var id = Guid.NewGuid().ToString("N");
            var dir = Path.Combine(_data.StagingRoot, id);
            Directory.CreateDirectory(dir);
            var zipPath = Path.Combine(dir, "backup.zip");
            try
            {
                await using (var zipFile = new FileStream(zipPath, FileMode.Create, FileAccess.Write))
                    await BackupCrypto.DecryptAsync(backup, zipFile, passphrase, ct);
                BackupManifest manifest;
                try
                {
                    using var zip = ZipFile.OpenRead(zipPath);
                    manifest = await ReadManifestAsync(zip, ct);
                    ValidateManifest(manifest, _maxExtractedBytes);
                    await ExtractVerifiedAsync(zip, manifest, dir, ct);
                }
                catch (InvalidDataException)
                {
                    throw new UserFacingException("This backup file is damaged, so it was not used.");
                }
                File.Delete(zipPath);
                foreach (var app in manifest.Apps)
                foreach (var db in app.Databases)
                    CheckDatabase(Path.Combine(dir, "apps", app.Slug, db), app.Title);
                SqliteConnection.ClearAllPools();

                var info = new StageInfo(id, DateTime.UtcNow, manifest);
                await File.WriteAllTextAsync(Path.Combine(dir, StageInfoFile), JsonSerializer.Serialize(info, BackupManifest.Json), ct);
                _logger.LogWarning("A restore of {Count} app(s) from a backup made {CreatedAt:u} is staged", manifest.Apps.Count, manifest.CreatedAt);
                return await DescribeAsync(info, ct);
            }
            catch
            {
                SqliteConnection.ClearAllPools();
                TryDeleteDirectory(dir);
                throw;
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>The staged restore waiting for confirmation, with each app's current state, or null.</summary>
    public async Task<StagedRestore?> CurrentAsync(CancellationToken ct = default)
    {
        var info = LoadStage();
        return info == null ? null : await DescribeAsync(info, ct);
    }

    public bool CancelStage()
    {
        var had = LoadStage() != null;
        ClearStaging();
        return had;
    }

    private StageInfo? LoadStage()
    {
        if (!Directory.Exists(_data.StagingRoot)) return null;
        foreach (var dir in Directory.EnumerateDirectories(_data.StagingRoot))
        {
            var file = Path.Combine(dir, StageInfoFile);
            if (!File.Exists(file)) continue;
            try
            {
                var info = JsonSerializer.Deserialize<StageInfo>(File.ReadAllText(file), BackupManifest.Json);
                if (info == null || info.Id != Path.GetFileName(dir)) continue;
                if (DateTime.UtcNow - info.StagedAt > StageLifetime) { TryDeleteDirectory(dir); continue; }
                return info;
            }
            catch (JsonException) { /* not ours: ignored and cleared with the rest */ }
        }
        return null;
    }

    /// <summary>Remove staged restores (all of them: only one waits at a time).</summary>
    public void ClearStaging()
    {
        if (!Directory.Exists(_data.StagingRoot)) return;
        foreach (var dir in Directory.EnumerateDirectories(_data.StagingRoot)) TryDeleteDirectory(dir);
    }

    private async Task<StagedRestore> DescribeAsync(StageInfo info, CancellationToken ct)
    {
        var apps = new List<StagedApp>();
        foreach (var a in info.Manifest.Apps)
        {
            var state = await _activity.CheckAsync(a.Slug, ct);
            apps.Add(new StagedApp(a.Slug, AtriumData.TitleOf(a.Slug), a.FileCount, a.Bytes, Directory.Exists(_data.AppDirectory(a.Slug)), state.Running, state.Reason));
        }
        return new StagedRestore(info.Id, info.StagedAt, info.Manifest.CreatedAt, info.Manifest.MachineName, info.Manifest.AppVersion, apps, info.Manifest.Notes);
    }

    internal static async Task<BackupManifest> ReadManifestAsync(ZipArchive zip, CancellationToken ct)
    {
        var entry = zip.GetEntry("manifest.json") ?? throw new UserFacingException("This backup has no manifest, so it was not used.");
        if (entry.Length > 64L * 1024 * 1024) throw new UserFacingException("This backup's manifest is too large, so it was not used.");
        await using var s = entry.Open();
        try
        {
            return await JsonSerializer.DeserializeAsync<BackupManifest>(s, BackupManifest.Json, ct)
                   ?? throw new UserFacingException("This backup's manifest is empty.");
        }
        catch (JsonException)
        {
            throw new UserFacingException("This backup's manifest could not be read.");
        }
    }

    /// <summary>Format, apps and paths: every file inside apps/&lt;one of the listed apps&gt;/, no "..", no rooted paths, within the size cap.</summary>
    internal static void ValidateManifest(BackupManifest m, long maxBytes)
    {
        if (m.FormatVersion > BackupManifest.CurrentFormat)
            throw new UserFacingException($"This backup was made by a newer version of Backup & Restore (format {m.FormatVersion}). Update Atrium first.");
        if (m.FormatVersion < 1 || m.Apps.Count == 0) throw new UserFacingException("This backup holds no apps.");
        var slugs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in m.Apps)
        {
            if (!AtriumData.IsValidSlug(a.Slug) || a.Slug == AtriumData.OwnSlug || !slugs.Add(a.Slug))
                throw new UserFacingException("This backup lists an unexpected app, so it was not used.");
            foreach (var db in a.Databases)
                if (!IsSafeRelative(db)) throw new UserFacingException("This backup contains an unexpected path, so it was not used.");
        }
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var f in m.Files)
        {
            var parts = f.Path.Split('/', 3);
            if (parts.Length != 3 || parts[0] != "apps" || !slugs.Contains(parts[1]) || !IsSafeRelative(parts[2]) || !paths.Add(f.Path))
                throw new UserFacingException("This backup contains an unexpected path, so it was not used.");
            if (f.Size < 0 || f.Sha256.Length != 64) throw new UserFacingException("This backup's manifest is damaged.");
            total += f.Size;
            if (total > maxBytes) throw new UserFacingException("This backup is larger than this app will unpack.");
        }
    }

    internal static bool IsSafeRelative(string rel)
    {
        if (string.IsNullOrWhiteSpace(rel) || rel.Length > 400 || rel.Contains('\\') || rel.Contains(':') || rel.StartsWith('/')) return false;
        foreach (var seg in rel.Split('/'))
            if (seg.Length == 0 || seg == "." || seg == ".." || seg.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || seg.EndsWith('.') || seg.EndsWith(' ')) return false;
        return true;
    }

    private static async Task ExtractVerifiedAsync(ZipArchive zip, BackupManifest manifest, string dir, CancellationToken ct)
    {
        var listed = manifest.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName == "manifest.json" || entry.FullName.EndsWith('/')) continue;
            if (!listed.ContainsKey(entry.FullName))
                throw new UserFacingException("This backup contains a file its manifest does not list, so it was not used.");
        }
        var root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
        var buffer = new byte[81920];
        foreach (var file in manifest.Files)
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.GetFullPath(Path.Combine(dir, file.Path));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new UserFacingException("This backup contains an unexpected path, so it was not used.");
            var entry = zip.GetEntry(file.Path) ?? throw new UserFacingException("This backup is missing a file its manifest lists, so it was not used.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long size = 0;
            await using (var input = entry.Open())
            await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
            {
                int n;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    size += n;
                    // Never write more than the manifest says (a zip bomb stops here).
                    if (size > file.Size) throw new UserFacingException("A file in this backup doesn't match its checksum, so the backup was not used.");
                    sha.AppendData(buffer, 0, n);
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                }
            }
            var hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            if (size != file.Size || hash != file.Sha256)
                throw new UserFacingException("A file in this backup doesn't match its checksum, so the backup was not used.");
        }
    }

    private static void CheckDatabase(string file, string title)
    {
        if (!File.Exists(file)) throw new UserFacingException($"The backup of {title} is missing its database, so it was not used.");
        using var check = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString());
        try
        {
            check.Open();
            using var cmd = check.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check";
            if (cmd.ExecuteScalar() as string != "ok") throw new UserFacingException($"The database of {title} in this backup failed SQLite's integrity check, so it was not used.");
        }
        catch (SqliteException)
        {
            throw new UserFacingException($"The database of {title} in this backup can't be opened, so it was not used.");
        }
    }

    // ── Apply ──────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<AppRestoreResult>> ApplyAsync(string stageId, IReadOnlyCollection<string> slugs, string? confirm, CancellationToken ct = default)
    {
        if (confirm != ConfirmWord) throw new UserFacingException($"Type {ConfirmWord} to confirm that these apps' data will be replaced.");
        if (slugs.Count == 0) throw new UserFacingException("Choose at least one app to restore.");
        await Gate.WaitAsync(ct);
        try
        {
            var info = LoadStage();
            if (info == null || info.Id != stageId) throw new UserFacingException("This restore is no longer waiting (it expired or was replaced). Check the backup again.");
            var bySlug = info.Manifest.Apps.ToDictionary(a => a.Slug, StringComparer.Ordinal);
            foreach (var s in slugs)
                if (!bySlug.ContainsKey(s)) throw new UserFacingException("One of the chosen apps isn't in this backup.");
            var stageDir = Path.Combine(_data.StagingRoot, info.Id, "apps");
            var results = await SwapInAsync(slugs.Distinct().ToList(), slug => Path.Combine(stageDir, slug),
                $"Before restoring the backup made {info.Manifest.CreatedAt:u}", ct);
            if (results.All(r => r.Restored)) ClearStaging();
            return results;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// Replace each app's live folder with <paramref name="sourceOf"/>(slug), keeping
    /// the live folder in a new rollback set. Refuses (before moving anything) if any app is running.
    /// </summary>
    private async Task<List<AppRestoreResult>> SwapInAsync(List<string> slugs, Func<string, string> sourceOf, string reason, CancellationToken ct)
    {
        var running = new List<StagedApp>();
        foreach (var slug in slugs)
        {
            var state = await _activity.CheckAsync(slug, ct);
            if (state.Running) running.Add(new StagedApp(slug, AtriumData.TitleOf(slug), 0, 0, true, true, state.Reason));
        }
        if (running.Count > 0) throw new AppsRunningException(running);

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + RandomNumberGenerator.GetHexString(4).ToLowerInvariant();
        var rollback = Path.Combine(_data.RollbackRoot, stamp);
        Directory.CreateDirectory(rollback);
        var results = new List<AppRestoreResult>();
        var kept = new List<string>();
        SqliteConnection.ClearAllPools();
        foreach (var slug in slugs)
        {
            var title = AtriumData.TitleOf(slug);
            var live = _data.AppDirectory(slug);
            var source = sourceOf(slug);
            var keptAt = Path.Combine(rollback, slug);
            if (!Directory.Exists(source)) { results.Add(new(slug, title, false, "Nothing to restore for this app.")); continue; }
            var movedAside = false;
            try
            {
                if (Directory.Exists(live)) { Directory.Move(live, keptAt); movedAside = true; }
                Directory.Move(source, live);
                if (movedAside) kept.Add(slug);
                results.Add(new(slug, title, true, null));
                _logger.LogWarning("Restored {Slug}; its previous data is kept in {Rollback}", slug, keptAt);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Restoring {Slug} failed", slug);
                if (movedAside && !Directory.Exists(live))
                {
                    try { Directory.Move(keptAt, live); }
                    catch (Exception back) when (back is IOException or UnauthorizedAccessException)
                    {
                        _logger.LogCritical(back, "Could not move {Kept} back to {Live}; move it by hand", keptAt, live);
                        kept.Add(slug);
                    }
                }
                results.Add(new(slug, title, false, "Its folder is in use. Stop the app in Atrium and try again."));
            }
        }
        if (kept.Count == 0) TryDeleteDirectory(rollback);
        else
            await File.WriteAllTextAsync(Path.Combine(rollback, RollbackInfoFile),
                JsonSerializer.Serialize(new RollbackRecord(DateTime.UtcNow, reason, kept), BackupManifest.Json), ct);
        return results;
    }

    private sealed record RollbackRecord(DateTime CreatedAt, string Reason, List<string> Apps);

    // ── Rollback copies ────────────────────────────────────────────────────

    public List<RollbackInfo> Rollbacks()
    {
        var list = new List<RollbackInfo>();
        if (!Directory.Exists(_data.RollbackRoot)) return list;
        foreach (var dir in Directory.EnumerateDirectories(_data.RollbackRoot))
        {
            var rec = ReadRollback(dir);
            if (rec == null) continue;
            var apps = rec.Apps.Where(a => AtriumData.IsValidSlug(a) && Directory.Exists(Path.Combine(dir, a))).ToList();
            if (apps.Count == 0) continue;
            long bytes = apps.Sum(a => BackupService.EnumerateAppFiles(Path.Combine(dir, a)).Sum(f => new FileInfo(f).Length));
            list.Add(new RollbackInfo(Path.GetFileName(dir), rec.CreatedAt, rec.Reason, apps, bytes));
        }
        return list.OrderByDescending(r => r.CreatedAt).ToList();
    }

    private static RollbackRecord? ReadRollback(string dir)
    {
        var file = Path.Combine(dir, RollbackInfoFile);
        if (!File.Exists(file)) return null;
        try { return JsonSerializer.Deserialize<RollbackRecord>(File.ReadAllText(file), BackupManifest.Json); }
        catch (JsonException) { return null; }
    }

    private string? RollbackDir(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '-'))) return null;
        var dir = Path.Combine(_data.RollbackRoot, name);
        return Directory.Exists(dir) && ReadRollback(dir) != null ? dir : null;
    }

    public bool DeleteRollback(string name)
    {
        var dir = RollbackDir(name);
        if (dir == null) return false;
        TryDeleteDirectory(dir);
        return true;
    }

    /// <summary>Put a rollback copy back in place of the apps' current data (which is kept as a new rollback).</summary>
    public async Task<IReadOnlyList<AppRestoreResult>> UndoAsync(string name, string? confirm, CancellationToken ct = default)
    {
        if (confirm != ConfirmWord) throw new UserFacingException($"Type {ConfirmWord} to confirm that these apps' data will be replaced.");
        await Gate.WaitAsync(ct);
        try
        {
            var dir = RollbackDir(name) ?? throw new UserFacingException("That rollback copy no longer exists.");
            var rec = ReadRollback(dir)!;
            var apps = rec.Apps.Where(a => AtriumData.IsValidSlug(a) && Directory.Exists(Path.Combine(dir, a))).ToList();
            if (apps.Count == 0) throw new UserFacingException("That rollback copy is empty.");
            var results = await SwapInAsync(apps, slug => Path.Combine(dir, slug), $"Before putting back the copy kept {rec.CreatedAt:u}", ct);
            if (!rec.Apps.Any(a => Directory.Exists(Path.Combine(dir, a)))) TryDeleteDirectory(dir);
            return results;
        }
        finally
        {
            Gate.Release();
        }
    }

    internal static void TryDeleteDirectory(string dir)
    {
        for (var i = 0; i < 3; i++)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(150); }
        }
    }
}
