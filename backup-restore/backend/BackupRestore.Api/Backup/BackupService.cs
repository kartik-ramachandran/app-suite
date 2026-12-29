using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using BackupRestore.Api.Services;

namespace BackupRestore.Api.Backup;

/// <summary>
/// Makes one encrypted backup (<see cref="BackupCrypto"/>) of chosen apps' data
/// folders under Atrium's data root: a zip of apps/&lt;slug&gt;/… plus manifest.json.
///
/// Databases are copied with SQLite's online backup API into a work folder first,
/// so a backup is consistent even while the app is running and writing; their
/// -wal/-shm/-journal companions are never copied. Other files are read with
/// sharing allowed; one that can't be read at all is skipped and named in the
/// manifest and the result.
/// </summary>
public sealed class BackupService
{
    public const int MinPassphraseLength = 12;
    public const string Extension = ".atbackup";

    // Temporary or derived content, never backed up.
    private static readonly string[] SkipDirectories = { "tmp", "temp", "cache", ".cache" };
    private static readonly string[] DbCompanions = { "-wal", "-shm", "-journal" };

    private readonly AtriumData _data;
    private readonly ILogger<BackupService> _logger;

    public BackupService(AtriumData data, ILogger<BackupService> logger)
    {
        _data = data;
        _logger = logger;
    }

    public static void ValidatePassphrase(string? passphrase)
    {
        if (string.IsNullOrEmpty(passphrase) || passphrase.Length < MinPassphraseLength)
            throw new UserFacingException($"Use a passphrase of at least {MinPassphraseLength} characters.");
        if (passphrase.Length > 1024) throw new UserFacingException("That passphrase is too long.");
    }

    public static string FileName(DateTime at) => $"atrium-backup-{at:yyyyMMdd-HHmmss}{Extension}";

    /// <summary>The apps to back up: <paramref name="requested"/>, or every app when it is null or empty.</summary>
    public List<string> ResolveApps(IReadOnlyCollection<string>? requested)
    {
        if (!_data.DataRootFound) throw new UserFacingException("Atrium's data folder wasn't found, so there is nothing to back up. Open this app from Atrium.");
        var all = _data.AppSlugs();
        if (requested == null || requested.Count == 0)
        {
            if (all.Count == 0) throw new UserFacingException("No app has saved anything yet, so there is nothing to back up.");
            return all;
        }
        var chosen = new List<string>();
        foreach (var slug in requested.Distinct())
        {
            if (!AtriumData.IsValidSlug(slug) || !all.Contains(slug)) throw new UserFacingException($"There is no app data called “{Shorten(slug)}”.");
            chosen.Add(slug);
        }
        return chosen;
    }

    private static string Shorten(string? s) => s == null ? "" : s.Length > 40 ? s[..40] : s;

    /// <summary>Write an encrypted backup of <paramref name="apps"/> to <paramref name="destination"/>.</summary>
    public async Task<BackupManifest> CreateAsync(string destination, string passphrase, IReadOnlyList<string> apps, CancellationToken ct = default)
    {
        ValidatePassphrase(passphrase);
        var work = Path.Combine(_data.WorkRoot, "backup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var tmp = destination + ".partial";
        try
        {
            var manifest = new BackupManifest
            {
                AppVersion = BackupManifest.CurrentAppVersion(),
                CreatedAt = DateTime.UtcNow,
                MachineName = Environment.MachineName,
            };
            manifest.Notes.Add("Atrium's own settings and AI keys are not in this backup: they are kept outside the data folder, sealed to this Windows account. After restoring on another computer, enter the AI keys again in Atrium's Settings.");

            await using (var file = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await using (var encrypted = BackupCrypto.Encrypt(file, passphrase))
                using (var zip = new ZipArchive(encrypted, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (var slug in apps)
                    {
                        ct.ThrowIfCancellationRequested();
                        manifest.Apps.Add(await AddAppAsync(zip, manifest, slug, work, ct));
                    }
                    var m = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                    await using var ms = m.Open();
                    await JsonSerializer.SerializeAsync(ms, manifest, BackupManifest.Json, ct);
                }
            }
            File.Move(tmp, destination, overwrite: true);
            _logger.LogInformation("Backup written: {Apps} apps, {Files} files", manifest.Apps.Count, manifest.Files.Count);
            return manifest;
        }
        finally
        {
            if (File.Exists(tmp)) TryDelete(tmp);
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(work, recursive: true); } catch (IOException) { /* best effort */ }
        }
    }

    private async Task<BackupAppEntry> AddAppAsync(ZipArchive zip, BackupManifest manifest, string slug, string work, CancellationToken ct)
    {
        var root = _data.AppDirectory(slug);
        var files = EnumerateAppFiles(root).ToList();
        var databases = files.Where(IsSqliteFile).ToList();
        var dbSet = new HashSet<string>(databases, StringComparer.OrdinalIgnoreCase);
        var companions = new HashSet<string>(databases.SelectMany(d => DbCompanions.Select(s => d + s)), StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();
        var dbRel = new List<string>();
        int count = 0;
        long bytes = 0;

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            if (companions.Contains(file)) continue;
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var entryName = $"apps/{slug}/{rel}";
            string source = file;
            if (dbSet.Contains(file))
            {
                source = Path.Combine(work, Guid.NewGuid().ToString("N") + ".db");
                try { SnapshotSqlite(file, source); }
                catch (SqliteException ex)
                {
                    _logger.LogWarning(ex, "Could not copy the database {Rel} of {Slug}", rel, slug);
                    skipped.Add(rel);
                    continue;
                }
                dbRel.Add(rel);
            }
            try
            {
                var entry = await AddFileAsync(zip, entryName, source, ct);
                manifest.Files.Add(entry);
                count++;
                bytes += entry.Size;
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Skipped {Rel} of {Slug}: it could not be read", rel, slug);
                skipped.Add(rel);
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.LogWarning(ex, "Skipped {Rel} of {Slug}: access denied", rel, slug);
                skipped.Add(rel);
            }
            finally
            {
                if (!ReferenceEquals(source, file)) TryDelete(source);
            }
        }
        if (skipped.Count > 0) manifest.Notes.Add($"{AtriumData.TitleOf(slug)}: {skipped.Count} file(s) could not be read and are not in this backup.");
        return new BackupAppEntry(slug, AtriumData.TitleOf(slug), count, bytes, dbRel, skipped);
    }

    /// <summary>Every file of an app folder, leaving out temporary folders and *.tmp/*.partial files.</summary>
    internal static IEnumerable<string> EnumerateAppFiles(string root)
    {
        if (!Directory.Exists(root)) yield break;
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(dir).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var entry in entries)
            {
                var name = Path.GetFileName(entry);
                var attrs = File.GetAttributes(entry);
                if ((attrs & FileAttributes.ReparsePoint) != 0) continue; // never follow links out of the folder
                if ((attrs & FileAttributes.Directory) != 0)
                {
                    if (dir == root && SkipDirectories.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                    stack.Push(entry);
                }
                else if (!name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".partial", StringComparison.OrdinalIgnoreCase))
                    yield return entry;
            }
        }
    }

    /// <summary>True when the file starts with SQLite's header ("SQLite format 3\0").</summary>
    internal static bool IsSqliteFile(string path)
    {
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[16];
            return s.Read(head) == 16 && head.SequenceEqual("SQLite format 3\0"u8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task<BackupFileEntry> AddFileAsync(ZipArchive zip, string entryName, string source, CancellationToken ct)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long size = 0;
        await using var output = entry.Open();
        var buffer = new byte[81920];
        int n;
        while ((n = await input.ReadAsync(buffer, ct)) > 0)
        {
            sha.AppendData(buffer, 0, n);
            await output.WriteAsync(buffer.AsMemory(0, n), ct);
            size += n;
        }
        return new BackupFileEntry(entryName, size, Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant());
    }

    /// <summary>A consistent copy of a (possibly live) SQLite database, through SQLite's online backup API.</summary>
    internal static void SnapshotSqlite(string databaseFile, string destination)
    {
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databaseFile, Mode = SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 30,
        }.ToString());
        source.Open();
        using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destination, Pooling = false }.ToString());
        target.Open();
        source.BackupDatabase(target);
    }

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
    }
}
