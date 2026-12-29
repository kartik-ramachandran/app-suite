using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using AgentHub.Api.Data;

namespace AgentHub.Api.Services.Chat;

/// <summary>Context added to a chat as system messages: calendar, travel preferences + live search, an attached recording.</summary>
public sealed class ChatContextBuilder
{
    private readonly PromptDbContext _db;
    private readonly WebSearchService _search;
    private readonly FlightPriceService _flights;
    private readonly ILogger<ChatContextBuilder> _logger;

    public ChatContextBuilder(PromptDbContext db, WebSearchService search, FlightPriceService flights, ILogger<ChatContextBuilder> logger)
    {
        _db = db;
        _search = search;
        _flights = flights;
        _logger = logger;
    }

    // Builds chat context from an attached Interaction Intelligence session:
    // its transcript plus any per-tool analyses the user already ran.
    public async Task<string?> InteractionAsync(string userId, string sessionId, CancellationToken ct)
    {
        try
        {
            var s = await _db.InteractionSessions
                .FirstOrDefaultAsync(x => x.Id == sessionId && x.UserId == userId, ct);
            if (s == null) return null;

            var sb = new StringBuilder();
            sb.AppendLine("ATTACHED INTERACTION RECORDING. Use this transcript and its analyses to answer the user's questions. Cite speakers and quote moments where useful.");
            sb.AppendLine($"Recording: {s.SourceLabel}");
            sb.AppendLine();
            sb.AppendLine("TRANSCRIPT:");
            var transcript = s.Transcript ?? string.Empty;
            sb.AppendLine(transcript.Length > 24000 ? transcript[..24000] + "…[truncated]" : transcript);

            try
            {
                var map = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(s.AnalysesJson ?? "{}");
                if (map is { Count: > 0 })
                {
                    sb.AppendLine();
                    sb.AppendLine("EXISTING ANALYSES (JSON, per tool):");
                    foreach (var kv in map)
                    {
                        sb.AppendLine($"## {kv.Key}");
                        sb.AppendLine(kv.Value.GetRawText());
                    }
                }
            }
            catch { /* analyses optional */ }

            return sb.ToString();
        }
        catch
        {
            return null;
        }
    }

    // Context for the Travel Planner bot: saved dietary preferences + live web search
    // results so place/food/price suggestions are current and personalised.
    public async Task<string> TravelAsync(string userId, string userMessage, CancellationToken ct)
    {
        var sb = new StringBuilder();

        try
        {
            var prefs = (await _db.Database.SqlQuery<string?>(
                $@"SELECT ""DietaryPreferences"" AS ""Value"" FROM ""UserTravelPrefs"" WHERE ""UserId""={userId}").ToListAsync(ct)).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(prefs))
                sb.AppendLine($"TRAVELLER'S SAVED DIETARY / FOOD PREFERENCES: {prefs}. Respect these in every food and restaurant suggestion.");
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Travel prefs load failed"); }

        try
        {
            if (!string.IsNullOrWhiteSpace(userMessage))
            {
                // Keep the user's own words as the query so specific intents survive
                // (e.g. "vegan Korean food in Lisbon" must not become a generic sightseeing search).
                // Only pad with travel terms when the message looks like a bare destination.
                var lower = userMessage.ToLowerInvariant();
                var foodIntent = System.Text.RegularExpressions.Regex.IsMatch(lower,
                    @"\b(food|foods|eat|eating|restaurant|restaurants|cuisine|dish|dishes|vegan|vegetarian|halal|kosher|gluten|street food|cafe|cafes|coffee|breakfast|brunch|lunch|dinner|dessert|bakery|bar|bars|michelin)\b");
                var placesIntent = System.Text.RegularExpressions.Regex.IsMatch(lower,
                    @"\b(visit|see|do|attraction|attractions|place|places|museum|museums|sight|sights|itinerary|tour|tours|things to do|day trip|hike|beach|nightlife|shopping|market|markets)\b");

                var query = foodIntent
                    ? $"{userMessage} best places to eat"
                    : placesIntent
                        ? userMessage
                        : $"{userMessage} travel things to do";

                var results = await _search.SearchAsync(query, 6);
                if (!string.IsNullOrWhiteSpace(results))
                {
                    sb.AppendLine();
                    sb.AppendLine($"LIVE WEB SEARCH RESULTS for \"{query}\" (use for current places, opening hours, prices, and events; prefer these over memory for anything time-sensitive; answer the user's SPECIFIC ask — if they asked for a particular cuisine or type of place, only recommend that):");
                    sb.AppendLine(results);
                }
            }
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Travel web search failed"); }

        // If they're asking about fares/best time to fly a route, add cached fare data.
        try
        {
            if (_flights.IsConfigured && !string.IsNullOrWhiteSpace(userMessage) &&
                System.Text.RegularExpressions.Regex.IsMatch(userMessage, @"\b(flight|fly|flying|fare|fares|airfare|ticket|cheapest|best time)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                var m = System.Text.RegularExpressions.Regex.Match(userMessage,
                    @"([A-Za-z][A-Za-z .'-]{1,28}?)\s+to\s+([A-Za-z][A-Za-z .'-]{1,28}?)(?:[.?!,;]|\s+in\b|\s+on\b|\s+for\b|\s+next\b|\s+this\b|$)",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    var insight = await _flights.GetInsightAsync(m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim(), null);
                    if (insight.Available && insight.Cheapest != null)
                    {
                        sb.AppendLine();
                        sb.AppendLine($"FLIGHT FARE INSIGHT (Travelpayouts cached fares) {insight.OriginCode}→{insight.DestinationCode}: cheapest around {insight.Cheapest.MonthLabel} (~{insight.Currency} {insight.Cheapest.Price}); priciest {insight.Priciest?.MonthLabel} (~{insight.Currency} {insight.Priciest?.Price}). {insight.Suggestion} Use this to recommend the best time to travel and to book.");
                    }
                }
            }
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Travel fare lookup failed"); }

        return sb.ToString().Trim();
    }

    public async Task<string> CalendarAsync(string userId, CancellationToken ct)
    {
        try
        {
            var from = DateTime.UtcNow.AddHours(-2).ToString("o");
            // Identifiers must be quoted: on Postgres the table is created as
            // "CalendarEvents" (SchemaStatements), so an unquoted reference folds to
            // lowercase and the query fails. SqlQuery (not SqlQueryRaw) turns the
            // interpolated values into real parameters — see AvailabilityService.
            var rows = await _db.Database.SqlQuery<CalendarContextRow>($@"
                SELECT ""Title"", ""Description"", ""Location"", ""MeetingLink"", ""StartDateTime"", ""EndDateTime"", ""OrganizerEmail"", ""OrganizerName"", ""AttendeesJson""
                FROM ""CalendarEvents""
                WHERE ""UserId"" = {userId} AND ""StartDateTime"" >= {from}
                ORDER BY ""StartDateTime""
                LIMIT 12").ToListAsync(ct);

            if (rows.Count == 0)
                return "CALENDAR CONTEXT: No upcoming synced calendar events were found. If the user asks about meetings or prep, ask them to connect Google Calendar or Outlook and sync their calendar.";

            var sb = new StringBuilder("CALENDAR CONTEXT: Upcoming synced meetings/events for the user. Use this to answer scheduling and meeting-prep questions. Do not invent events.\n");
            foreach (var e in rows)
            {
                sb.AppendLine($"- {e.StartDateTime} to {e.EndDateTime}: {e.Title}");
                if (!string.IsNullOrWhiteSpace(e.OrganizerName) || !string.IsNullOrWhiteSpace(e.OrganizerEmail))
                    sb.AppendLine($"  Organizer: {e.OrganizerName} {e.OrganizerEmail}".Trim());
                if (!string.IsNullOrWhiteSpace(e.Location))
                    sb.AppendLine($"  Location: {e.Location}");
                if (!string.IsNullOrWhiteSpace(e.MeetingLink))
                    sb.AppendLine($"  Meeting link: {e.MeetingLink}");
                if (!string.IsNullOrWhiteSpace(e.Description))
                    sb.AppendLine($"  Notes: {e.Description[..Math.Min(e.Description.Length, 400)]}");
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load calendar context for Agent Chat");
            return "CALENDAR CONTEXT: Calendar events could not be loaded. Ask the user to connect or sync their calendar if meeting prep requires live calendar data.";
        }
    }

    private sealed class CalendarContextRow
    {
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string? Location { get; set; }
        public string? MeetingLink { get; set; }
        public string StartDateTime { get; set; } = string.Empty;
        public string EndDateTime { get; set; } = string.Empty;
        public string? OrganizerEmail { get; set; }
        public string? OrganizerName { get; set; }
        public string? AttendeesJson { get; set; }
    }
}
