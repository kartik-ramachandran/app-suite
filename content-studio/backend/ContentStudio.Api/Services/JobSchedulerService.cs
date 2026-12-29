using Microsoft.EntityFrameworkCore;
using ContentStudio.Api.Data;
using ContentStudio.Api.Models;

namespace ContentStudio.Api.Services;

/// <summary>
/// Runs due <see cref="ScheduledJob"/>s every few minutes.
///
/// Safe to run on several instances at once: a job is only run by the
/// instance that atomically claims it (<see cref="TryClaimAsync"/> moves its
/// NextRunAt forward with a conditional UPDATE; only one UPDATE can match).
/// Each job runs in its own DI scope and DbContext, so one job's tracked
/// entities or failed SaveChanges cannot leak into the next. Runs left
/// "running" by a crashed process are marked failed by <see cref="SweepStaleRunsAsync"/>.
/// </summary>
public class JobSchedulerService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<JobSchedulerService> _logger;
    private readonly TimeSpan _checkInterval = TimeSpan.FromMinutes(5);
    private readonly TimeSpan _staleRunTimeout;

    public JobSchedulerService(IServiceScopeFactory scopeFactory, ILogger<JobSchedulerService> logger, IConfiguration config)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _staleRunTimeout = TimeSpan.FromMinutes(Math.Max(1, config.GetValue("Jobs:StaleRunTimeoutMinutes", 120)));
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        _logger.LogInformation("Job Scheduler started");

        // A run still "running" from before this process started can never finish.
        await SweepAsync(ct);

        using var timer = new PeriodicTimer(_checkInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                // Also each tick: another instance may have died mid-run.
                await SweepAsync(ct);
                try { await RunDueJobsAsync(ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex) { _logger.LogError(ex, "Error in job scheduler tick"); }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { /* shutting down */ }
    }

    private async Task SweepAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PromptDbContext>();
            var swept = await SweepStaleRunsAsync(db, DateTime.UtcNow - _staleRunTimeout, ct);
            if (swept > 0)
                _logger.LogWarning("Marked {Count} job run(s) failed that were still 'running' after {Timeout}", swept, _staleRunTimeout);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { _logger.LogError(ex, "Stale job-run sweep failed"); }
    }

    /// <summary>Marks runs that have been "running" since before <paramref name="startedBefore"/> as failed.</summary>
    public static Task<int> SweepStaleRunsAsync(PromptDbContext db, DateTime startedBefore, CancellationToken ct = default) =>
        db.JobRuns
            .Where(r => r.Status == "running" && r.CreatedAt < startedBefore)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, "failed")
                .SetProperty(r => r.ErrorMessage, "Interrupted: the server stopped before this run finished."), ct);

    /// <summary>
    /// Claims a due job for this instance by moving its NextRunAt from the value
    /// we observed to <paramref name="nextRunAt"/> in one conditional UPDATE.
    /// Exactly one concurrent caller sees a row affected; the rest get false.
    /// </summary>
    public static async Task<bool> TryClaimAsync(PromptDbContext db, int jobId, DateTime observedNextRunAt, DateTime? nextRunAt, CancellationToken ct = default)
    {
        var claimedAt = DateTime.UtcNow;
        var rows = await db.ScheduledJobs
            .Where(j => j.Id == jobId && j.IsActive && j.NextRunAt == observedNextRunAt)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.NextRunAt, nextRunAt)
                .SetProperty(j => j.LastRunAt, claimedAt), ct);
        return rows == 1;
    }

    private async Task RunDueJobsAsync(CancellationToken ct)
    {
        List<(int Id, DateTime NextRunAt)> due;
        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PromptDbContext>();
            var aiService = scope.ServiceProvider.GetRequiredService<IAIService>();
            await ConsolidateMemoriesIfDueAsync(db, aiService, ct);

            var now = DateTime.UtcNow;
            due = (await db.ScheduledJobs.AsNoTracking()
                    .Where(j => j.IsActive && j.NextRunAt != null && j.NextRunAt <= now)
                    .Select(j => new { j.Id, j.NextRunAt })
                    .ToListAsync(ct))
                .Select(j => (j.Id, j.NextRunAt!.Value))
                .ToList();
        }

        foreach (var (jobId, observedNextRunAt) in due)
        {
            ct.ThrowIfCancellationRequested();
            try { await RunOneJobAsync(jobId, observedNextRunAt, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { _logger.LogError(ex, "Job {JobId} could not be run", jobId); }
        }
    }

    private async Task RunOneJobAsync(int jobId, DateTime observedNextRunAt, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PromptDbContext>();
        var aiService = scope.ServiceProvider.GetRequiredService<IAIService>();
        var chainService = scope.ServiceProvider.GetRequiredService<ChainExecutionService>();
        var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();

        var job = await db.ScheduledJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job == null) return;

        // Another instance (or an earlier tick) got there first.
        if (!await TryClaimAsync(db, jobId, observedNextRunAt, CalculateNextRun(job), ct)) return;
        await db.Entry(job).ReloadAsync(ct);

        var run = new JobRun { JobId = job.Id, UserId = job.UserId, Status = "running" };
        db.JobRuns.Add(run);
        await db.SaveChangesAsync(ct);

        try
        {
            var result = await ExecuteJobAsync(job, aiService, chainService, ct);
            run.Status = "success";
            run.ResultText = result;
            job.LastRunStatus = "success";

            if (!string.IsNullOrWhiteSpace(job.DeliverToEmail))
            {
                await emailService.SendEmailAsync(job.DeliverToEmail,
                    $"[GenPrompt] Job result: {job.Name}",
                    $"<h2>{job.Name}</h2><p>Your scheduled job ran successfully.</p><hr/><pre>{result}</pre>");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            run.Status = "failed";
            run.ErrorMessage = "Interrupted: the server was shutting down.";
            job.LastRunStatus = "failed";
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Job {JobId} failed", job.Id);
            run.Status = "failed";
            run.ErrorMessage = ex.Message;
            job.LastRunStatus = "failed";
        }

        job.LastRunAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    // autoDream-style: consolidate each user's memories once per week
    private static readonly TimeSpan ConsolidationInterval = TimeSpan.FromDays(7);
    private const string ConsolidationKey = "system:last_memory_consolidation";

    private async Task ConsolidateMemoriesIfDueAsync(PromptDbContext db, IAIService aiService, CancellationToken ct)
    {
        try
        {
            // Two set-based queries instead of one per user every tick: users with
            // enough memories to be worth consolidating, and every user's marker.
            var candidates = await db.UserMemories.AsNoTracking()
                .Where(m => !m.Key.StartsWith("system:"))
                .GroupBy(m => m.UserId)
                .Where(g => g.Count() >= 10)
                .Select(g => g.Key)
                .ToListAsync(ct);
            if (candidates.Count == 0) return;

            var lastRuns = (await db.UserMemories.AsNoTracking()
                    .Where(m => m.Key == ConsolidationKey)
                    .Select(m => new { m.UserId, m.Value })
                    .ToListAsync(ct))
                .GroupBy(m => m.UserId)
                .ToDictionary(g => g.Key, g => DateTime.TryParse(g.First().Value, out var dt) ? dt : DateTime.MinValue);

            var dueUsers = candidates
                .Where(u => DateTime.UtcNow - lastRuns.GetValueOrDefault(u, DateTime.MinValue) >= ConsolidationInterval)
                .ToList();

            foreach (var userId in dueUsers)
            {
                ct.ThrowIfCancellationRequested();
                var marker = await db.UserMemories
                    .FirstOrDefaultAsync(m => m.UserId == userId && m.Key == ConsolidationKey, ct);

                var memories = await db.UserMemories
                    .Where(m => m.UserId == userId && !m.Key.StartsWith("system:"))
                    .ToListAsync(ct);

                if (memories.Count < 10) continue;

                var raw = string.Join("\n", memories.Select(m => $"- {m.Key}: {m.Value}"));
                var prompt = $"Consolidate and deduplicate the following user memories into a clean, concise set. Merge related items, remove redundancies, and keep only facts that would be useful in future conversations. Return as a JSON array of {{\"key\":\"...\",\"value\":\"...\"}} objects.\n\n{raw}";

                var response = await aiService.TestPromptAsync(new PromptTestRequest { PromptContent = prompt }, ct);
                var json = response.Result.Trim();
                var start = json.IndexOf('[');
                var end = json.LastIndexOf(']');
                if (start < 0 || end < 0) continue;

                var consolidated = System.Text.Json.JsonSerializer.Deserialize<List<Dictionary<string, string>>>(json[start..(end + 1)]);
                if (consolidated == null || consolidated.Count == 0) continue;

                // Replace memories with consolidated set
                db.UserMemories.RemoveRange(memories);
                foreach (var item in consolidated)
                {
                    if (!item.TryGetValue("key", out var k) || !item.TryGetValue("value", out var v)) continue;
                    db.UserMemories.Add(new UserMemory { UserId = userId, Key = k, Value = v, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
                }

                // Update marker
                if (marker != null) { marker.Value = DateTime.UtcNow.ToString("O"); marker.UpdatedAt = DateTime.UtcNow; }
                else db.UserMemories.Add(new UserMemory { UserId = userId, Key = ConsolidationKey, Value = DateTime.UtcNow.ToString("O"), CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });

                await db.SaveChangesAsync(ct);
                _logger.LogInformation("Consolidated {Count} memories for user {UserId}", memories.Count, userId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Memory consolidation failed");
        }
    }

    private async Task<string> ExecuteJobAsync(
        ScheduledJob job, IAIService aiService,
        ChainExecutionService chainService, CancellationToken ct)
    {
        if (job.AgentType == "chain" && job.ChainId.HasValue)
        {
            var result = await chainService.ExecuteChainAsync(job.ChainId.Value, job.Input, job.UserId, ct: ct);
            return result.FinalOutput ?? "No output";
        }

        if (job.AgentType == "social")
        {
            using var scope = _scopeFactory.CreateScope();
            var content = scope.ServiceProvider.GetRequiredService<ContentGenerationService>();
            // Input may be "platforms=linkedin,twitter|topic text"; fall back to all platforms + whole input as topic.
            string topic = job.Input;
            List<string>? platforms = null;
            var m = System.Text.RegularExpressions.Regex.Match(job.Input, @"^\s*platforms\s*=\s*([a-z, ]+)\|(.*)$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
            if (m.Success)
            {
                platforms = m.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                topic = m.Groups[2].Value.Trim();
            }
            var posts = await content.GenerateSocialPackAsync(topic, "professional", platforms, ct: ct);
            return FormatSocialPack(posts, topic);
        }

        if (job.AgentType == "agent")
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PromptDbContext>();
            var runner = scope.ServiceProvider.GetRequiredService<AgentRunnerService>();
            var agentIdStr = job.Input.Split(':').FirstOrDefault() ?? "";
            var agentInput = job.Input.Contains(':') ? job.Input[(job.Input.IndexOf(':') + 1)..].Trim() : job.Input;
            if (int.TryParse(agentIdStr, out var agentId))
            {
                var agent = await db.Agents.FirstOrDefaultAsync(a => a.Id == agentId && a.UserId == job.UserId, ct);
                if (agent != null)
                {
                    var result = await runner.RunAsync(agent, agentInput, job.UserId, ct: ct);
                    return result.FinalOutput ?? "No output";
                }
            }
        }

        var response = await aiService.TestPromptAsync(new PromptTestRequest
        {
            PromptContent = job.Input,
            UserInput = $"Run scheduled at {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC"
        }, ct);
        return response.Result;
    }

    private static readonly Dictionary<string, string> SocialLabels = new()
    {
        ["linkedin"] = "LinkedIn", ["twitter"] = "X (Twitter)", ["instagram"] = "Instagram",
        ["facebook"] = "Facebook", ["threads"] = "Threads", ["tiktok"] = "TikTok",
        ["newsletter"] = "Newsletter (email)",
    };

    public static string FormatSocialPack(Dictionary<string, string> posts, string topic)
    {
        if (posts.Count == 0) return "No posts could be generated for this topic.";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Your ready-to-post social pack for: {topic}");
        sb.AppendLine();
        foreach (var (key, text) in posts)
        {
            var label = SocialLabels.TryGetValue(key, out var l) ? l : key;
            sb.AppendLine($"── {label} ──");
            sb.AppendLine(text.Trim());
            sb.AppendLine();
        }
        return sb.ToString().Trim();
    }

    public static DateTime? CalculateNextRun(ScheduledJob job)
    {
        if (!job.IsActive) return null;
        var now = DateTime.UtcNow;

        return job.Schedule switch
        {
            "once" => null, // one-off, don't reschedule
            "daily" => now.Date.AddDays(1).AddHours(job.Hour),
            "weekly" => GetNextWeekday(now, job.DayOfWeek, job.Hour),
            "monthly" => GetNextMonthDay(now, job.DayOfMonth, job.Hour),
            _ => now.AddDays(1)
        };
    }

    private static DateTime GetNextWeekday(DateTime from, int targetDow, int hour)
    {
        var daysAhead = ((targetDow - (int)from.DayOfWeek + 7) % 7);
        if (daysAhead == 0) daysAhead = 7;
        return from.Date.AddDays(daysAhead).AddHours(hour);
    }

    private static DateTime GetNextMonthDay(DateTime from, int day, int hour)
    {
        var next = new DateTime(from.Year, from.Month, Math.Min(day, DateTime.DaysInMonth(from.Year, from.Month)), hour, 0, 0, DateTimeKind.Utc);
        if (next <= from) next = next.AddMonths(1);
        return next;
    }
}
