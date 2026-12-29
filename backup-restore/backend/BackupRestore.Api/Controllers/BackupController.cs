using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using BackupRestore.Api.Backup;
using BackupRestore.Api.Services;

namespace BackupRestore.Api.Controllers;

/// <summary>Backups of every Atrium app's data, and their schedule.</summary>
[ApiController]
[Route("api/backup")]
[Authorize]
public sealed partial class BackupController : ControllerBase
{
    private readonly AtriumData _data;
    private readonly BackupService _backups;
    private readonly ScheduleService _schedule;
    private readonly AppActivity _activity;
    private readonly ILogger<BackupController> _logger;

    public BackupController(AtriumData data, BackupService backups, ScheduleService schedule, AppActivity activity, ILogger<BackupController> logger)
    {
        _data = data;
        _backups = backups;
        _schedule = schedule;
        _activity = activity;
        _logger = logger;
    }

    /// <summary>Every app's data folder, its size, whether it is running, and when it was last backed up.</summary>
    [HttpGet("overview")]
    public async Task<IActionResult> Overview(CancellationToken ct)
    {
        var last = await _schedule.LastBackupPerAppAsync(ct);
        var apps = new List<object>();
        foreach (var slug in _data.AppSlugs())
        {
            var dir = _data.AppDirectory(slug);
            var files = BackupService.EnumerateAppFiles(dir).ToList();
            var state = await _activity.CheckAsync(slug, ct);
            apps.Add(new
            {
                slug,
                title = AtriumData.TitleOf(slug),
                sizeBytes = files.Sum(f => SafeLength(f)),
                fileCount = files.Count,
                running = state.Running,
                lastBackupAt = last.TryGetValue(slug, out var at) ? at : (DateTime?)null,
            });
        }
        var runs = await _schedule.RecentRunsAsync(50, ct);
        return Ok(new
        {
            dataRootFound = _data.DataRootFound,
            dataRoot = _data.DataRoot,
            apps,
            lastBackupAt = runs.FirstOrDefault(r => r.Status == "ok")?.CreatedAt,
            minPassphraseLength = BackupService.MinPassphraseLength,
            schedule = await ScheduleView(ct),
        });
    }

    private static long SafeLength(string file)
    {
        try { return new FileInfo(file).Length; } catch (IOException) { return 0; }
    }

    public sealed record CreateBackupRequest(string? Passphrase, List<string>? Apps);

    /// <summary>Create a backup of the chosen apps (all when none are chosen) and download it.</summary>
    [HttpPost]
    [EnableRateLimiting("heavy")]
    public async Task<IActionResult> Create([FromBody] CreateBackupRequest request, CancellationToken ct)
    {
        List<string> apps;
        try
        {
            BackupService.ValidatePassphrase(request.Passphrase);
            apps = _backups.ResolveApps(request.Apps);
        }
        catch (UserFacingException ex) { return BadRequest(new { error = ex.Message }); }

        var name = BackupService.FileName(DateTime.Now);
        Directory.CreateDirectory(_data.WorkRoot);
        var temp = Path.Combine(_data.WorkRoot, Guid.NewGuid().ToString("N") + BackupService.Extension);
        BackupManifest manifest;
        try
        {
            manifest = await _backups.CreateAsync(temp, request.Passphrase!, apps, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Backup failed");
            BackupService.TryDelete(temp);
            var message = ex is UserFacingException u ? u.Message : "The backup could not be made. See this app's log in Atrium.";
            await _schedule.RecordAsync("download", name, 0, "failed", message, apps, CancellationToken.None);
            return StatusCode(ex is UserFacingException ? 400 : 500, new { error = message });
        }
        var size = new FileInfo(temp).Length;
        await _schedule.RecordAsync("download", name, size, "ok", null, apps, ct);
        var skipped = manifest.Apps.Sum(a => a.Skipped.Count);
        Response.Headers["X-Backup-Apps"] = manifest.Apps.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Response.Headers["X-Backup-Skipped"] = skipped.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Response.Headers.AccessControlExposeHeaders = "Content-Disposition, X-Backup-Apps, X-Backup-Skipped";
        var stream = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920,
            FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        return File(stream, "application/octet-stream", name);
    }

    [HttpGet("history")]
    public async Task<IActionResult> History(CancellationToken ct)
    {
        var runs = await _schedule.RecentRunsAsync(50, ct);
        return Ok(runs.Select(r => new
        {
            r.Id, r.CreatedAt, r.Kind, r.FileName, r.SizeBytes, r.Status, r.Error,
            apps = r.Apps.Split(',', StringSplitOptions.RemoveEmptyEntries),
        }));
    }

    // ── Schedule ────────────────────────────────────────────────────────────

    private async Task<object> ScheduleView(CancellationToken ct)
    {
        var s = await _schedule.GetAsync(ct);
        var runs = await _schedule.RecentRunsAsync(50, ct);
        var lastScheduled = runs.FirstOrDefault(r => r.Kind == "scheduled");
        return new
        {
            enabled = s.Enabled,
            folder = s.Folder,
            hour = s.Hour,
            retentionCount = s.RetentionCount,
            passphraseSet = s.ProtectedPassphrase != null,
            apps = s.Apps.Split(',', StringSplitOptions.RemoveEmptyEntries),
            nextRunAt = s.Enabled ? ScheduleService.NextRun(DateTime.Now, s.Hour, s.LastRunAt?.ToLocalTime()) : (DateTime?)null,
            lastRunAt = lastScheduled?.CreatedAt,
            lastRunStatus = lastScheduled?.Status,
            lastRunError = lastScheduled?.Error,
        };
    }

    [HttpGet("schedule")]
    public async Task<IActionResult> Schedule(CancellationToken ct) => Ok(await ScheduleView(ct));

    [HttpPut("schedule")]
    public async Task<IActionResult> SaveSchedule([FromBody] ScheduleInput input, CancellationToken ct)
    {
        try
        {
            await _schedule.SaveAsync(input, ct);
            return Ok(await ScheduleView(ct));
        }
        catch (UserFacingException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost("schedule/run")]
    [EnableRateLimiting("heavy")]
    public async Task<IActionResult> RunNow(CancellationToken ct)
    {
        var r = await _schedule.RunAsync(ct);
        return r.Ok ? Ok(new { fileName = r.FileName, sizeBytes = r.SizeBytes, schedule = await ScheduleView(ct) }) : BadRequest(new { error = r.Error });
    }

    [GeneratedRegex(@"^atrium-backup-\d{8}-\d{6}\.atbackup$")]
    internal static partial Regex ScheduledName();

    /// <summary>The backups in the schedule's folder, newest first.</summary>
    [HttpGet("schedule/files")]
    public async Task<IActionResult> ScheduledFiles(CancellationToken ct)
    {
        var s = await _schedule.GetAsync(ct);
        if (s.Folder == null || !Directory.Exists(s.Folder)) return Ok(Array.Empty<object>());
        var files = new DirectoryInfo(s.Folder).GetFiles("atrium-backup-*" + BackupService.Extension)
            .Where(f => ScheduledName().IsMatch(f.Name))
            .OrderByDescending(f => f.Name, StringComparer.Ordinal)
            .Select(f => new { name = f.Name, sizeBytes = f.Length, createdAt = f.LastWriteTimeUtc });
        return Ok(files);
    }
}

/// <summary>Restoring apps' data from a backup, and the rollback copies a restore keeps.</summary>
[ApiController]
[Route("api/restore")]
[Authorize]
public sealed class RestoreController : ControllerBase
{
    /// <summary>The largest backup file accepted for upload (4 GiB).</summary>
    public const long MaxUploadBytes = 4L * 1024 * 1024 * 1024;

    private readonly RestoreService _restore;
    private readonly ScheduleService _schedule;
    private readonly ILogger<RestoreController> _logger;

    public RestoreController(RestoreService restore, ScheduleService schedule, ILogger<RestoreController> logger)
    {
        _restore = restore;
        _schedule = schedule;
        _logger = logger;
    }

    private async Task<IActionResult> Guarded(Func<Task<IActionResult>> action, string failure)
    {
        try { return await action(); }
        catch (UserFacingException ex) { return BadRequest(new { error = ex.Message }); }
        catch (AppsRunningException ex)
        {
            var names = string.Join(", ", ex.Running.Select(r => r.Title));
            return Conflict(new
            {
                error = $"Stop {names} in Atrium first: a running app's data can't be replaced under it.",
                running = ex.Running.Select(r => new { r.Slug, r.Title, reason = r.RunningReason }),
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "{Failure}", failure);
            return StatusCode(500, new { error = failure + " See this app's log in Atrium." });
        }
    }

    /// <summary>Upload a backup: it is decrypted and checked, and waits for confirmation. Nothing is replaced yet.</summary>
    [HttpPost("stage")]
    [EnableRateLimiting("heavy")]
    [RequestSizeLimit(MaxUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
    public Task<IActionResult> Stage(IFormFile? file, [FromForm] string? passphrase, CancellationToken ct) => Guarded(async () =>
    {
        if (file == null || file.Length == 0) return BadRequest(new { error = "Choose a backup file." });
        if (file.Length > MaxUploadBytes) return BadRequest(new { error = "That file is larger than 4 GB." });
        await using var stream = file.OpenReadStream();
        return Ok(await _restore.StageAsync(stream, passphrase ?? "", ct));
    }, "The backup could not be checked.");

    public sealed record StageFromFolderRequest(string? Name, string? Passphrase);

    /// <summary>Check a backup from the schedule's folder instead of an upload.</summary>
    [HttpPost("stage-from-folder")]
    [EnableRateLimiting("heavy")]
    public Task<IActionResult> StageFromFolder([FromBody] StageFromFolderRequest req, CancellationToken ct) => Guarded(async () =>
    {
        var s = await _schedule.GetAsync(ct);
        if (s.Folder == null || req.Name == null || !BackupController.ScheduledName().IsMatch(req.Name))
            return BadRequest(new { error = "Choose one of the scheduled backups." });
        var path = Path.Combine(s.Folder, req.Name);
        if (!System.IO.File.Exists(path)) return NotFound(new { error = "That backup is no longer in the folder." });
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Ok(await _restore.StageAsync(stream, req.Passphrase ?? "", ct));
    }, "The backup could not be checked.");

    [HttpGet("stage")]
    public async Task<IActionResult> Current(CancellationToken ct)
    {
        var current = await _restore.CurrentAsync(ct);
        return current == null ? NoContent() : Ok(current);
    }

    [HttpDelete("stage")]
    public IActionResult Cancel() => Ok(new { cancelled = _restore.CancelStage() });

    public sealed record ApplyRequest(string? StageId, List<string>? Apps, string? Confirm);

    /// <summary>Replace the chosen apps' data with the staged backup's. Each app must be stopped in Atrium.</summary>
    [HttpPost("apply")]
    [EnableRateLimiting("heavy")]
    public Task<IActionResult> Apply([FromBody] ApplyRequest req, CancellationToken ct) => Guarded(async () =>
    {
        var results = await _restore.ApplyAsync(req.StageId ?? "", req.Apps ?? new(), req.Confirm, ct);
        _logger.LogWarning("Restore applied: {Apps}", string.Join(", ", results.Select(r => $"{r.Slug}={(r.Restored ? "ok" : "failed")}")));
        return Ok(new { results });
    }, "The restore failed.");

    [HttpGet("rollbacks")]
    public IActionResult Rollbacks() => Ok(_restore.Rollbacks());

    [HttpDelete("rollbacks/{name}")]
    public IActionResult DeleteRollback(string name) =>
        _restore.DeleteRollback(name) ? Ok(new { deleted = name }) : NotFound(new { error = "That rollback copy no longer exists." });

    public sealed record UndoRequest(string? Confirm);

    [HttpPost("rollbacks/{name}/undo")]
    [EnableRateLimiting("heavy")]
    public Task<IActionResult> Undo(string name, [FromBody] UndoRequest req, CancellationToken ct) => Guarded(async () =>
        Ok(new { results = await _restore.UndoAsync(name, req.Confirm, ct) }), "Putting the copy back failed.");
}
