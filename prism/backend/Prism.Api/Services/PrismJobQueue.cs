using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Prism.Api.Data;
using Prism.Api.Models;

namespace Prism.Api.Services;

/// <summary>
/// Where finished Prism jobs keep their report and output file, so the client
/// can fetch them after the job completes. Results are kept for 24 hours.
///
/// Lives under the data directory (<see cref="DataPaths"/>), not the OS temp
/// directory: temp is cleared on reboot and per-container, so a restart used to
/// lose every result the user had not downloaded yet. The output file is stored
/// raw — never base64 inside the report JSON.
/// </summary>
public sealed class PrismResultStore
{
    private static readonly JsonSerializerOptions JsonWeb = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan ResultTtl = TimeSpan.FromHours(24);

    public string Root { get; }

    public PrismResultStore(IConfiguration config, IHostEnvironment env)
        : this(Path.Combine(DataPaths.DataDirectory(config, env), "prism-results")) { }

    public PrismResultStore(string root)
    {
        Root = root;
        Directory.CreateDirectory(Root);
    }

    private string JobDir(int jobId) => Path.Combine(Root, jobId.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public async Task SaveAsync(int jobId, PrismResult result, CancellationToken ct = default)
    {
        var dir = JobDir(jobId);
        Directory.CreateDirectory(dir);
        if (result.Download is { } dl && dl.Base64.Length > 0)
        {
            await File.WriteAllBytesAsync(Path.Combine(dir, "output.bin"), Convert.FromBase64String(dl.Base64), ct);
            dl.Base64 = string.Empty;   // streamed by the download endpoint instead
        }
        await File.WriteAllTextAsync(Path.Combine(dir, "report.json"), JsonSerializer.Serialize(result, JsonWeb), ct);
    }

    public PrismResult? LoadReport(int jobId)
    {
        var path = Path.Combine(JobDir(jobId), "report.json");
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<PrismResult>(File.ReadAllText(path), JsonWeb); }
        catch (JsonException) { return null; }
        catch (IOException) { return null; }
    }

    public string? GetOutputPath(int jobId)
    {
        var path = Path.Combine(JobDir(jobId), "output.bin");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Best-effort removal of results past their TTL.</summary>
    public void CleanupExpired()
    {
        try
        {
            var cutoff = DateTime.UtcNow - ResultTtl;
            foreach (var dir in Directory.EnumerateDirectories(Root))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(dir) < cutoff)
                        Directory.Delete(dir, true);
                }
                catch (IOException) { /* another worker may be touching it */ }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { /* never let cleanup break job submission */ }
    }
}

/// <summary>One queued Prism tool run. The upload has already been saved to <see cref="InputDir"/>.</summary>
public sealed record PrismWorkItem(
    int JobId,
    string Tool,
    string? InputPath,
    string? InputDir,
    string? OriginalName,
    Dictionary<string, string> Args);

/// <summary>
/// Bounded in-memory queue between the Prism endpoints and <see cref="PrismWorker"/>.
/// Replaces fire-and-forget <c>Task.Run</c>, which had no limit on how many
/// files were processed at once and ignored shutdown.
///
/// <c>Prism:QueueCapacity</c> (default 32) caps waiting jobs; when it is full,
/// <see cref="TryEnqueue"/> returns false and the endpoint answers 503.
/// <c>Prism:MaxConcurrency</c> (default 2) caps jobs running at once.
/// </summary>
public sealed class PrismJobQueue
{
    private readonly Channel<PrismWorkItem> _channel;

    public int Capacity { get; }
    public int MaxConcurrency { get; }

    public PrismJobQueue(IConfiguration config)
        : this(config.GetValue("Prism:QueueCapacity", 32), config.GetValue("Prism:MaxConcurrency", 2)) { }

    public PrismJobQueue(int capacity, int maxConcurrency)
    {
        Capacity = Math.Max(1, capacity);
        MaxConcurrency = Math.Max(1, maxConcurrency);
        _channel = Channel.CreateBounded<PrismWorkItem>(new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,   // TryWrite then fails instead of dropping
            SingleWriter = false,
            SingleReader = false,
        });
    }

    /// <summary>Queue a job; false when the queue is full (or shutting down).</summary>
    public bool TryEnqueue(PrismWorkItem item) => _channel.Writer.TryWrite(item);

    public int Count => _channel.Reader.Count;

    internal ChannelReader<PrismWorkItem> Reader => _channel.Reader;

    /// <summary>Stop accepting work (called on shutdown).</summary>
    internal void Complete() => _channel.Writer.TryComplete();
}

/// <summary>
/// Runs queued Prism jobs, at most <see cref="PrismJobQueue.MaxConcurrency"/>
/// at a time, each in its own DI scope. On shutdown it stops taking work and
/// marks anything still queued as failed (the queue is in memory and will not
/// survive the restart), and on startup it fails Prism jobs left "running" by a
/// previous process.
/// </summary>
public sealed class PrismWorker : BackgroundService
{
    private const string ModuleName = "prism";
    private const string InterruptedMessage = "Processing was interrupted by a server restart. Please run it again.";

    private readonly PrismJobQueue _queue;
    private readonly PrismResultStore _results;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PrismWorker> _logger;
    private readonly TimeSpan _staleAfter;

    public PrismWorker(PrismJobQueue queue, PrismResultStore results, IServiceScopeFactory scopes, IConfiguration config, ILogger<PrismWorker> logger)
    {
        _queue = queue;
        _results = results;
        _scopes = scopes;
        _logger = logger;
        _staleAfter = TimeSpan.FromMinutes(Math.Max(1, config.GetValue("Prism:StaleJobMinutes", 60)));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await SweepInterruptedAsync(stoppingToken);

        var workers = Enumerable.Range(0, _queue.MaxConcurrency)
            .Select(_ => WorkLoopAsync(stoppingToken))
            .ToArray();
        await Task.WhenAll(workers);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _queue.Complete();
        await base.StopAsync(cancellationToken);

        // Anything that never started will not run after the restart.
        while (_queue.Reader.TryRead(out var item))
        {
            await FailQueuedAsync(item, InterruptedMessage);
            DeleteInput(item);
        }
    }

    private async Task WorkLoopAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var item in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                try { await RunAsync(item, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    await FailQueuedAsync(item, InterruptedMessage);
                    throw;
                }
                catch (Exception ex)
                {
                    // RunAsync records its own failures; this is the last line of
                    // defence so one job can never stop the worker.
                    _logger.LogError(ex, "Prism job {JobId} crashed the worker loop", item.JobId);
                }
                finally
                {
                    DeleteInput(item);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { /* shutting down */ }
    }

    private async Task RunAsync(PrismWorkItem item, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PromptDbContext>();
        var jobLog = scope.ServiceProvider.GetRequiredService<JobLogService>();
        var service = scope.ServiceProvider.GetRequiredService<PrismService>();

        var job = await db.ModuleJobs.FindAsync(new object[] { item.JobId }, ct);
        if (job == null) return;

        try
        {
            var result = await service.RunToolAsync(item.Tool, item.InputPath, item.OriginalName, item.Args, ct);
            // The work is done: record it even if shutdown has started meanwhile.
            await _results.SaveAsync(item.JobId, result, CancellationToken.None);
            await jobLog.CompleteAsync(job, result.Headline);

            // Weave the run's summary (headline/metrics/findings — never the
            // dataset) into the knowledge cosmos.
            var weaver = scope.ServiceProvider.GetRequiredService<KnowledgeWeaverService>();
            await weaver.CaptureAsync(job.UserId, job.Title, SummaryText(result), "prism", "fetched", $"prism-job:{item.JobId}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await jobLog.FailAsync(job, "This run was interrupted by a server restart. Please run it again.");
            throw;
        }
        catch (InvalidOperationException ex)
        {
            await jobLog.FailAsync(job, ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Prism job {JobId} ({Tool}) failed", item.JobId, item.Tool);
            await jobLog.FailAsync(job, "Something went wrong processing this file. Make sure it is a valid CSV, TSV, JSON, or XLSX file.");
        }
    }

    /// <summary>Fails Prism jobs a previous process left "running" (its in-memory queue is gone).</summary>
    private async Task SweepInterruptedAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PromptDbContext>();
            var cutoff = DateTime.UtcNow - _staleAfter;
            var swept = await db.ModuleJobs
                .Where(j => j.Module == ModuleName && j.Status == "running" && j.CreatedAt < cutoff)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(j => j.Status, "failed")
                    .SetProperty(j => j.ErrorMessage, InterruptedMessage)
                    .SetProperty(j => j.CompletedAt, DateTime.UtcNow), ct);
            if (swept > 0) _logger.LogWarning("Marked {Count} interrupted Prism job(s) failed", swept);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { _logger.LogError(ex, "Prism interrupted-job sweep failed"); }
    }

    private async Task FailQueuedAsync(PrismWorkItem item, string message)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PromptDbContext>();
            var jobLog = scope.ServiceProvider.GetRequiredService<JobLogService>();
            var job = await db.ModuleJobs.FindAsync(item.JobId);
            if (job != null && job.Status == "running") await jobLog.FailAsync(job, message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not mark Prism job {JobId} as interrupted", item.JobId);
        }
    }

    private static void DeleteInput(PrismWorkItem item)
    {
        if (string.IsNullOrEmpty(item.InputDir)) return;
        try { Directory.Delete(item.InputDir, true); } catch { /* best effort */ }
    }

    /// <summary>A run's report as plain summary text (headline, metrics, findings) — never the rows or the file.</summary>
    internal static string SummaryText(PrismResult result)
    {
        var sb = new System.Text.StringBuilder();
        if (!string.IsNullOrWhiteSpace(result.Headline)) sb.AppendLine(result.Headline);
        foreach (var m in result.Metrics) sb.AppendLine($"{m.Label}: {m.Value}");
        foreach (var s in result.Sections)
        {
            if (!string.IsNullOrWhiteSpace(s.Heading)) sb.AppendLine(s.Heading);
            foreach (var item in s.Items) sb.AppendLine($"- {item}");
        }
        return sb.ToString().Trim();
    }
}
