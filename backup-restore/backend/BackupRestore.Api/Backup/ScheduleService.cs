using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using BackupRestore.Api.Data;
using BackupRestore.Api.Models;
using BackupRestore.Api.Services;

namespace BackupRestore.Api.Backup;

public sealed record ScheduleInput(bool Enabled, string? Folder, int Hour, int RetentionCount, string? Passphrase, List<string>? Apps);

/// <summary>
/// The daily backup to a folder the person chooses, keeping the newest N files.
/// Off by default. The passphrase has to be kept for an unattended backup: it is
/// encrypted with ASP.NET Data Protection, whose keys sit in this app's data
/// folder and are themselves sealed with DPAPI to this Windows account. This app's
/// folder is never in a backup, so a backup never carries it.
/// </summary>
public sealed class ScheduleService
{
    public const int MaxRetention = 365;
    private readonly IServiceScopeFactory _scopes;
    private readonly BackupService _backups;
    private readonly AtriumData _data;
    private readonly IDataProtector _protector;
    private readonly ILogger<ScheduleService> _logger;
    private readonly SemaphoreSlim _running = new(1, 1);

    public ScheduleService(IServiceScopeFactory scopes, BackupService backups, AtriumData data, IDataProtectionProvider protection, ILogger<ScheduleService> logger)
    {
        _scopes = scopes;
        _backups = backups;
        _data = data;
        _protector = protection.CreateProtector("BackupRestore.SchedulePassphrase.v1");
        _logger = logger;
    }

    public async Task<ScheduleSettings> GetAsync(CancellationToken ct = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.ScheduleSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == 1, ct) ?? new ScheduleSettings();
    }

    public async Task<ScheduleSettings> SaveAsync(ScheduleInput input, CancellationToken ct = default)
    {
        if (input.Hour is < 0 or > 23) throw new UserFacingException("Choose an hour between 0 and 23.");
        if (input.RetentionCount is < 1 or > MaxRetention) throw new UserFacingException($"Keep between 1 and {MaxRetention} backups.");
        var apps = (input.Apps ?? new()).Distinct().ToList();
        if (apps.Any(a => !AtriumData.IsValidSlug(a) || _data.IsSelf(a))) throw new UserFacingException("One of the chosen apps isn't valid.");

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.ScheduleSettings.FirstOrDefaultAsync(s => s.Id == 1, ct);
        if (row == null) { row = new ScheduleSettings { Id = 1 }; db.ScheduleSettings.Add(row); }

        string? folder = string.IsNullOrWhiteSpace(input.Folder) ? row.Folder : ValidateFolder(input.Folder);
        if (!string.IsNullOrEmpty(input.Passphrase))
        {
            BackupService.ValidatePassphrase(input.Passphrase);
            row.ProtectedPassphrase = _protector.Protect(input.Passphrase);
        }
        if (input.Enabled)
        {
            if (folder == null) throw new UserFacingException("Choose the folder the backups go to.");
            if (row.ProtectedPassphrase == null) throw new UserFacingException("Set the passphrase the scheduled backups are encrypted with.");
        }
        // Turning it on starts the count from now: the first backup is at the next chosen hour, not straight away.
        if (input.Enabled && !row.Enabled) row.LastRunAt = DateTime.UtcNow;
        row.Enabled = input.Enabled;
        row.Folder = folder;
        row.Hour = input.Hour;
        row.RetentionCount = input.RetentionCount;
        row.Apps = string.Join(',', apps);
        row.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        _logger.LogInformation("Scheduled backups {State}, daily at {Hour}:00, keeping {Count}", row.Enabled ? "on" : "off", row.Hour, row.RetentionCount);
        return row;
    }

    /// <summary>
    /// A folder backups may go to: a full path, outside Atrium's data folder (a
    /// backup there would be lost with the data it protects) and outside system
    /// folders. Created if missing, and checked to be writable.
    /// </summary>
    internal string ValidateFolder(string folder)
    {
        folder = folder.Trim().Trim('"');
        if (folder.Length > 260 || !Path.IsPathFullyQualified(folder))
            throw new UserFacingException("Use a full folder path, for example D:\\Backups\\Atrium.");
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (Path.GetPathRoot(full) == full + Path.DirectorySeparatorChar || Path.GetPathRoot(full) == full)
            throw new UserFacingException("Choose a folder, not the top of a drive.");
        if (_data.DataRoot != null && (AtriumData.IsUnder(full, _data.DataRoot) || AtriumData.IsUnder(_data.DataRoot, full)))
            throw new UserFacingException("Choose a folder outside Atrium's data folder: a backup kept with the data it protects is lost with it.");
        if (AtriumData.IsUnder(full, _data.OwnDirectory))
            throw new UserFacingException("Choose a folder outside this app's data folder.");
        foreach (var sys in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.System })
        {
            var p = Environment.GetFolderPath(sys);
            if (!string.IsNullOrEmpty(p) && AtriumData.IsUnder(full, p)) throw new UserFacingException("Choose a folder outside the system folders.");
        }
        try
        {
            Directory.CreateDirectory(full);
            var probe = Path.Combine(full, ".atrium-write-test-" + RandomNumberGenerator.GetHexString(8));
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger.LogWarning(ex, "Backup folder is not writable");
            throw new UserFacingException("That folder can't be written to. Choose another.");
        }
        return full;
    }

    /// <summary>
    /// When the next scheduled backup is due, on this computer's clock: today at
    /// <paramref name="hour"/>, unless one already ran since then (then tomorrow).
    /// </summary>
    public static DateTime NextRun(DateTime nowLocal, int hour, DateTime? lastRunLocal)
    {
        var today = nowLocal.Date.AddHours(hour);
        if (lastRunLocal is { } last && last >= today) return today.AddDays(1);
        return today;
    }

    /// <summary>True when a backup should run now (missed ones run on the next check, once).</summary>
    public static bool IsDue(DateTime nowLocal, int hour, DateTime? lastRunLocal) => NextRun(nowLocal, hour, lastRunLocal) <= nowLocal;

    /// <summary>The newest <paramref name="keep"/> scheduled backups stay; older ones in the folder are deleted.</summary>
    internal static List<string> Prune(string folder, int keep)
    {
        var deleted = new List<string>();
        if (!Directory.Exists(folder)) return deleted;
        var old = new DirectoryInfo(folder).GetFiles("atrium-backup-*" + BackupService.Extension)
            .OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(Math.Max(1, keep));
        foreach (var f in old)
        {
            try { f.Delete(); deleted.Add(f.Name); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* left for next time */ }
        }
        return deleted;
    }

    public sealed record RunResult(bool Ok, string? FileName, long SizeBytes, string? Error);

    /// <summary>Run the scheduled backup now (from the timer or the "Run now" button).</summary>
    public async Task<RunResult> RunAsync(CancellationToken ct = default)
    {
        if (!await _running.WaitAsync(0, ct)) return new RunResult(false, null, 0, "A scheduled backup is already running.");
        try
        {
            var s = await GetAsync(ct);
            if (s.Folder == null || s.ProtectedPassphrase == null) return new RunResult(false, null, 0, "Choose a folder and a passphrase first.");
            var name = BackupService.FileName(DateTime.Now);
            string error;
            List<string> apps = new();
            try
            {
                string passphrase;
                try { passphrase = _protector.Unprotect(s.ProtectedPassphrase); }
                catch (CryptographicException) { throw new UserFacingException("The saved passphrase can't be read on this computer or account. Enter it again."); }
                Directory.CreateDirectory(s.Folder);
                var chosen = s.Apps.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(a => _data.AppSlugs().Contains(a)).ToList();
                apps = _backups.ResolveApps(chosen.Count > 0 ? chosen : null);
                var path = Path.Combine(s.Folder, name);
                await _backups.CreateAsync(path, passphrase, apps, ct);
                var size = new FileInfo(path).Length;
                await RecordAsync("scheduled", name, size, "ok", null, apps, ct);
                Prune(s.Folder, s.RetentionCount);
                _logger.LogInformation("Scheduled backup written: {File}", name);
                return new RunResult(true, name, size, null);
            }
            catch (UserFacingException ex) { error = ex.Message; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                _logger.LogError(ex, "Scheduled backup failed");
                error = "The backup could not be written. Check that the folder is reachable and has space.";
            }
            await RecordAsync("scheduled", name, 0, "failed", error, apps, CancellationToken.None);
            return new RunResult(false, null, 0, error);
        }
        finally
        {
            await MarkRunAsync(ct);
            _running.Release();
        }
    }

    private async Task MarkRunAsync(CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.ScheduleSettings.FirstOrDefaultAsync(s => s.Id == 1, ct);
        if (row == null) return;
        row.LastRunAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task RecordAsync(string kind, string? fileName, long size, string status, string? error, IEnumerable<string> apps, CancellationToken ct = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.BackupRuns.Add(new BackupRun
        {
            CreatedAt = DateTime.UtcNow, Kind = kind, FileName = fileName, SizeBytes = size, Status = status, Error = error,
            Apps = string.Join(',', apps),
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<BackupRun>> RecentRunsAsync(int take, CancellationToken ct = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.BackupRuns.AsNoTracking().OrderByDescending(r => r.Id).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
    }

    /// <summary>The last successful backup of each app.</summary>
    public async Task<Dictionary<string, DateTime>> LastBackupPerAppAsync(CancellationToken ct = default)
    {
        var map = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var r in (await RecentRunsAsync(500, ct)).Where(r => r.Status == "ok"))
        foreach (var slug in r.Apps.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (!map.ContainsKey(slug)) map[slug] = r.CreatedAt;
        return map;
    }
}

/// <summary>Checks once a minute whether the daily backup is due.</summary>
public sealed class BackupScheduler : BackgroundService
{
    private readonly ScheduleService _schedule;
    private readonly ILogger<BackupScheduler> _logger;

    public BackupScheduler(ScheduleService schedule, ILogger<BackupScheduler> logger)
    {
        _schedule = schedule;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                var s = await _schedule.GetAsync(stoppingToken);
                if (s.Enabled && ScheduleService.IsDue(DateTime.Now, s.Hour, s.LastRunAt?.ToLocalTime()))
                    await _schedule.RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "The backup schedule check failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
