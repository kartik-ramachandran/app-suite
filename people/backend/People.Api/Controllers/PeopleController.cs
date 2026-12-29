using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using People.Api.Models;
using People.Api.Services;

namespace People.Api.Controllers;

/// <summary>
/// People: a personal contact book that joins Life Manager relationships,
/// Meeting Manager attendees, business cards (photo or vCard) and people you add,
/// with catch-up and birthday nudges. Every row is personal data, so sign-in
/// only, and another user's id is a 404.
/// </summary>
[ApiController]
[Route("api/people")]
[Authorize]
public sealed class PeopleController : ControllerBase
{
    private readonly PeopleService _people;
    private readonly CardScan _scan;
    private readonly ILogger<PeopleController> _logger;

    public PeopleController(PeopleService people, CardScan scan, ILogger<PeopleController> logger)
    {
        _people = people; _scan = scan; _logger = logger;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    /// <summary>Today in the browser's IANA zone (<c>?tz=</c>), so "birthday today" means the user's today; UTC otherwise.</summary>
    private static DateOnly TodayIn(string? tz) =>
        !string.IsNullOrWhiteSpace(tz) && tz.Length <= 64 && TimeZoneInfo.TryFindSystemTimeZoneById(tz.Trim(), out var zone)
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone))
            : DateOnly.FromDateTime(DateTime.UtcNow);

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? tz, CancellationToken ct)
    {
        var all = await _people.ViewsAsync(UserId, TodayIn(tz), ct);
        return Ok(new
        {
            items = all,
            tags = all.SelectMany(p => p.Tags).Distinct().Order(StringComparer.Ordinal).ToList(),
            counts = new { total = all.Count, reconnect = all.Count(p => p.ReconnectDue), birthdays = all.Count(p => p.DaysToBirthday is <= 14) },
            scanAvailable = _scan.IsAvailable,
        });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, [FromQuery] string? tz, CancellationToken ct)
    {
        var p = await _people.GetAsync(UserId, id, ct);
        if (p == null) return NotFound();
        var view = await _people.ViewAsync(UserId, id, TodayIn(tz), ct);
        return Ok(new { person = view, timeline = await _people.TimelineAsync(UserId, p, ct) });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] PersonInput input, [FromQuery] string? tz, CancellationToken ct)
    {
        try
        {
            var row = await _people.CreateAsync(UserId, PeopleService.Clean(input), "manual", ct);
            return Ok(PeopleService.View(row, TodayIn(tz)));
        }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] PersonInput input, [FromQuery] string? tz, CancellationToken ct)
    {
        PersonInput clean;
        try { clean = PeopleService.Clean(input); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        var row = await _people.UpdateAsync(UserId, id, clean, ct);
        return row == null ? NotFound() : Ok(PeopleService.View(row, TodayIn(tz)));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct) =>
        await _people.DeleteAsync(UserId, id, ct) ? NoContent() : NotFound();

    [HttpPost("{id:int}/interactions")]
    public async Task<IActionResult> AddInteraction(int id, [FromBody] InteractionInput input, [FromQuery] string? tz, CancellationToken ct)
    {
        try
        {
            var row = await _people.AddInteractionAsync(UserId, id, input, TodayIn(tz), ct);
            return row == null ? NotFound() : Ok(new { row.Id, row.PersonId, row.Date, row.Kind, row.Note });
        }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:int}/interactions/{interactionId:int}")]
    public async Task<IActionResult> DeleteInteraction(int id, int interactionId, CancellationToken ct) =>
        await _people.DeleteInteractionAsync(UserId, id, interactionId, ct) ? NoContent() : NotFound();

    /// <summary>Fold the people in <c>ids</c> into this one.</summary>
    [HttpPost("{id:int}/merge")]
    public async Task<IActionResult> Merge(int id, [FromBody] MergeInput input, [FromQuery] string? tz, CancellationToken ct)
    {
        var ids = input.Ids ?? [];
        if (ids.Count == 0 || ids.Count > 50) return BadRequest(new { message = "Choose between 1 and 50 people to merge in." });
        var row = await _people.MergeAsync(UserId, id, ids, ct);
        return row == null ? NotFound() : Ok(PeopleService.View(row, TodayIn(tz)));
    }

    /// <summary>Save a card (from the photo scan, after the person checked it): links to an existing person by email, then name, or creates one.</summary>
    [HttpPost("from-card")]
    public async Task<IActionResult> FromCard([FromBody] CardContactInput card, [FromQuery] string? tz, CancellationToken ct)
    {
        try
        {
            var (row, created) = await _people.SaveCardAsync(UserId, card, "card-scan", ct);
            return Ok(new { status = created ? "created" : "linked", person = PeopleService.View(row, TodayIn(tz)) });
        }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Read a business card from a photo. Nothing is saved; the fields come back to check.</summary>
    [HttpPost("scan")]
    [EnableRateLimiting("ai-generation")]
    [RequestSizeLimit(4_000_000)]
    public async Task<IActionResult> Scan([FromBody] ScanInput input)
    {
        if (CardScan.Check(input.ImageData) is { } problem) return BadRequest(new { message = problem });
        if (!_scan.IsAvailable)
            return StatusCode(503, new { message = "AI isn't set up, so photos can't be read. Add the contact by hand or paste a vCard; add an AI provider in Atrium's settings to scan cards.", code = "ai-unavailable" });
        try
        {
            var card = await _scan.ReadAsync(input.ImageData!);
            return card == null
                ? BadRequest(new { message = "That doesn't look like a business card. Try a clear, flat photo." })
                : Ok(card);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Card scan failed");
            return StatusCode(502, new { message = "Could not read that card. Try a clearer photo." });
        }
    }

    [HttpPost("import/vcard")]
    [RequestSizeLimit(2_500_000)]
    public async Task<IActionResult> ImportVCard([FromBody] VCardInput input, CancellationToken ct)
    {
        try { return Ok(await _people.ImportVCardsAsync(UserId, input.Text ?? "", ct)); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("import/life-manager")]
    public async Task<IActionResult> ImportLifeManager(CancellationToken ct) => Ok(await _people.ImportLifeManagerAsync(UserId, ct));

    [HttpPost("import/meetings")]
    public async Task<IActionResult> ImportMeetings([FromQuery] string? tz, CancellationToken ct) =>
        Ok(await _people.ImportMeetingsAsync(UserId, TodayIn(tz), ct));
}
