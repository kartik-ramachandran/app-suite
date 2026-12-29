using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Today.Api.Data;
using Today.Api.Models;

namespace Today.Api.Services.Briefing;

/// <summary>
/// Files the optional morning notification. Every minute it looks for people
/// whose local time has passed their chosen time and who haven't had today's
/// yet. The day is claimed with a conditional UPDATE of LastSentDate first, so a
/// restart never repeats it. The notification waits in TodayNotifications until
/// the page picks it up (banner + system notification, see the frontend).
/// </summary>
public sealed class MorningNotifier : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<MorningNotifier> _logger;

    public MorningNotifier(IServiceScopeFactory scopes, ILogger<MorningNotifier> logger) { _scopes = scopes; _logger = logger; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken); }
        catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(DateTime.UtcNow, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { _logger.LogWarning(ex, "Morning notification sweep failed"); }
            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One sweep at <paramref name="utcNow"/>; returns how many notifications were filed.</summary>
    public async Task<int> RunOnceAsync(DateTime utcNow, CancellationToken ct = default)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var briefing = scope.ServiceProvider.GetRequiredService<BriefingService>();
        var enabled = await db.BriefingSettings.AsNoTracking().Where(s => s.Enabled).ToListAsync(ct);
        var filed = 0;
        foreach (var s in enabled)
        {
            var zone = BriefingTime.FindZone(s.TimeZone) ?? TimeZoneInfo.Utc;
            var localNow = BriefingTime.LocalNow(utcNow, zone);
            if (BriefingTime.ParseClock(s.SendAt) is not { } at || !BriefingTime.IsDue(localNow, at, s.LastSentDate)) continue;
            var today = DateOnly.FromDateTime(localNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var claimed = await db.BriefingSettings
                .Where(x => x.Id == s.Id && x.Enabled && (x.LastSentDate == null || x.LastSentDate != today))
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.LastSentDate, today), ct);
            if (claimed != 1) continue;

            try
            {
                var result = await briefing.BuildAsync(s.UserId, zone, utcNow, ct);
                var headline = BriefingService.Headline(result);
                if (!await db.TodayNotifications.AnyAsync(n => n.UserId == s.UserId && n.Day == today, ct))
                {
                    db.TodayNotifications.Add(new TodayNotification { UserId = s.UserId, Day = today, Headline = headline });
                    await db.SaveChangesAsync(ct);
                }
                filed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Morning notification for user {UserId} failed", s.UserId);
            }
        }
        return filed;
    }
}
