using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Today.Api.Data;
using Today.Api.Models;
using Today.Api.Services;
using Today.Api.Services.Briefing;

namespace Today.Api.Controllers;

/// <summary>
/// The daily briefing: one morning page joining bills, calendar, plants,
/// follow-ups, people and recent activity from the other Atrium apps. The AI
/// summary is optional and the page works fully without a provider.
/// </summary>
[ApiController]
[Route("api/briefing")]
[Authorize]
public sealed class BriefingController : ControllerBase
{
    private readonly BriefingService _briefing;
    private readonly AppDbContext _db;
    private readonly AiClient _ai;
    private readonly ILogger<BriefingController> _logger;

    public BriefingController(BriefingService briefing, AppDbContext db, AiClient ai, ILogger<BriefingController> logger)
    {
        _briefing = briefing; _db = db; _ai = ai; _logger = logger;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    /// <param name="tz">The browser's IANA time zone; falls back to the saved one, then UTC.</param>
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] string? tz, CancellationToken ct)
    {
        var zone = await _briefing.ResolveZoneAsync(UserId, tz, ct);
        var result = await _briefing.BuildAsync(UserId, zone, DateTime.UtcNow, ct);
        var settings = await _briefing.GetSettingsAsync(UserId, ct);
        var summary = await _briefing.CachedSummaryAsync(UserId, DateOnly.Parse(result.Date, CultureInfo.InvariantCulture), ct);
        return Ok(new
        {
            date = result.Date,
            timeZone = result.TimeZone,
            total = result.Total,
            headline = BriefingService.Headline(result),
            sections = result.Sections,
            summary,
            showSummary = settings?.ShowSummary == true,
            aiAvailable = _ai.IsAvailable,
        });
    }

    public sealed class SummaryRequest
    {
        public string? Tz { get; set; }
        public bool Refresh { get; set; }
    }

    /// <summary>A three-sentence summary of today's briefing, cached per user per day.</summary>
    [HttpPost("summary")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Summary([FromBody] SummaryRequest? req, CancellationToken ct)
    {
        var zone = await _briefing.ResolveZoneAsync(UserId, req?.Tz, ct);
        var result = await _briefing.BuildAsync(UserId, zone, DateTime.UtcNow, ct);
        var day = DateOnly.Parse(result.Date, CultureInfo.InvariantCulture);
        if (req?.Refresh != true && await _briefing.CachedSummaryAsync(UserId, day, ct) is { } cached)
            return Ok(new { summary = cached, cached = true });

        if (!_ai.IsAvailable)
            return StatusCode(503, new { message = "AI isn't set up, so there's no summary. Add an AI provider in Atrium's settings; everything else on this page works without it.", code = "ai-unavailable" });
        try
        {
            var text = (await _ai.CompleteTextAsync(
                "You write a calm morning briefing. In exactly three short plain sentences, say what matters most today: " +
                "anything overdue first, then today's meetings, then the rest. No lists, no markdown, no greetings, " +
                "no invented facts. If nothing needs attention, say so warmly.",
                BriefingService.AsText(result), maxTokens: 300)).Trim();
            if (text.Length == 0) return StatusCode(502, new { message = "The AI returned an empty summary. Try again." });
            if (text.Length > 1200) text = text[..1200];
            await _briefing.SaveSummaryAsync(UserId, day, text, ct);
            return Ok(new { summary = text, cached = false });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Briefing summary failed");
            return StatusCode(502, new { message = "Could not write a summary right now. Try again shortly." });
        }
    }

    public sealed class SettingsInput
    {
        public bool Enabled { get; set; }
        public string? SendAt { get; set; }
        public string? TimeZone { get; set; }
        public bool ShowSummary { get; set; }
    }

    private static object SettingsView(BriefingSettings? s) => new
    {
        enabled = s?.Enabled == true,
        sendAt = s?.SendAt ?? "07:30",
        timeZone = s?.TimeZone ?? "UTC",
        showSummary = s?.ShowSummary == true,
        lastSentDate = s?.LastSentDate,
    };

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings(CancellationToken ct) => Ok(SettingsView(await _briefing.GetSettingsAsync(UserId, ct)));

    [HttpPut("settings")]
    public async Task<IActionResult> SaveSettings([FromBody] SettingsInput input, CancellationToken ct)
    {
        var sendAt = BriefingTime.ParseClock(input.SendAt);
        if (sendAt == null) return BadRequest(new { message = "Choose a time as HH:mm, for example 07:30." });
        var zone = BriefingTime.FindZone(input.TimeZone);
        if (zone == null) return BadRequest(new { message = "That time zone isn't recognised." });

        var row = await _db.BriefingSettings.FirstOrDefaultAsync(s => s.UserId == UserId, ct);
        var wasOn = row?.Enabled == true;
        if (row == null) { row = new BriefingSettings { UserId = UserId }; _db.BriefingSettings.Add(row); }
        // Switching it on after today's time has passed starts tomorrow, not with an instant notification.
        var localNow = BriefingTime.LocalNow(DateTime.UtcNow, zone);
        if (input.Enabled && !wasOn && BriefingTime.IsDue(localNow, sendAt.Value, row.LastSentDate))
            row.LastSentDate = DateOnly.FromDateTime(localNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        row.Enabled = input.Enabled;
        row.SendAt = sendAt.Value.ToString("HH:mm", CultureInfo.InvariantCulture);
        row.TimeZone = zone.Id;
        row.ShowSummary = input.ShowSummary;
        row.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(SettingsView(row));
    }

    /// <summary>The newest morning notification not yet dismissed (within the last two days), or 204.</summary>
    [HttpGet("notifications/pending")]
    public async Task<IActionResult> Pending(CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddDays(-2);
        var n = await _db.TodayNotifications.AsNoTracking()
            .Where(x => x.UserId == UserId && x.SeenAt == null && x.CreatedAt >= since)
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        return n == null ? NoContent() : Ok(new { id = n.Id, day = n.Day, headline = n.Headline, createdAt = n.CreatedAt });
    }

    [HttpPost("notifications/{id:int}/seen")]
    public async Task<IActionResult> Seen(int id, CancellationToken ct)
    {
        var n = await _db.TodayNotifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == UserId, ct);
        if (n == null) return NotFound();
        n.SeenAt ??= DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }
}
