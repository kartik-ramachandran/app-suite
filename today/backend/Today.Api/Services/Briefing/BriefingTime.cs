using System.Globalization;
using System.Text.RegularExpressions;

namespace Today.Api.Services.Briefing;

/// <summary>
/// Time-zone arithmetic for the briefing: what "today" is for the user, whether
/// a calendar event falls in it, and when the morning notification is due.
/// Pure, so it is tested without a clock.
/// </summary>
public static partial class BriefingTime
{
    /// <summary>An IANA (or Windows) zone id, or null when it isn't one.</summary>
    public static TimeZoneInfo? FindZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 64) return null;
        return TimeZoneInfo.TryFindSystemTimeZoneById(id.Trim(), out var zone) ? zone : null;
    }

    public static DateTime LocalNow(DateTime utcNow, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), zone);

    public static DateOnly LocalToday(DateTime utcNow, TimeZoneInfo zone) => DateOnly.FromDateTime(LocalNow(utcNow, zone));

    /// <summary>The UTC instants a local day starts and ends at (DST-aware).</summary>
    public static (DateTime StartUtc, DateTime EndUtc) DayBoundsUtc(DateOnly day, TimeZoneInfo zone) =>
        (ToUtc(day.ToDateTime(TimeOnly.MinValue), zone), ToUtc(day.AddDays(1).ToDateTime(TimeOnly.MinValue), zone));

    private static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        // A local midnight skipped by a DST change doesn't exist; step forward to the first real minute.
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(30);
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    /// <summary>
    /// A stored event time as UTC. Google stores an offset ("…+13:00" or "Z");
    /// Outlook stores a bare local time with the zone in a separate column.
    /// </summary>
    public static DateTime? ParseEventInstant(string? value, string? eventZone)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (HasOffset().IsMatch(v))
            return DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto) ? dto.UtcDateTime : null;
        if (!DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) return null;
        return ToUtc(local, FindZone(eventZone) ?? TimeZoneInfo.Utc);
    }

    /// <summary>
    /// Whether an event touches <paramref name="day"/> in <paramref name="zone"/>.
    /// All-day events are dates, not instants: they cover start-date up to (not
    /// including) end-date, whatever the zone.
    /// </summary>
    public static bool OnDay(string? start, string? end, string? eventZone, bool allDay, DateOnly day, TimeZoneInfo zone)
    {
        if (allDay)
        {
            var s = DateOnly.TryParse(start?.Length >= 10 ? start[..10] : start, CultureInfo.InvariantCulture, out var sd) ? sd : (DateOnly?)null;
            if (s == null) return false;
            var e = DateOnly.TryParse(end?.Length >= 10 ? end[..10] : end, CultureInfo.InvariantCulture, out var ed) ? ed : s.Value;
            if (e <= s) e = s.Value.AddDays(1);
            return day >= s && day < e;
        }
        var startUtc = ParseEventInstant(start, eventZone);
        if (startUtc == null) return false;
        var endUtc = ParseEventInstant(end, eventZone) ?? startUtc.Value;
        var (dayStart, dayEnd) = DayBoundsUtc(day, zone);
        // Overlap; a zero-length event counts when it starts inside the day.
        return startUtc < dayEnd && (endUtc > dayStart || startUtc >= dayStart);
    }

    /// <summary>"HH:mm" → a time of day, or null.</summary>
    public static TimeOnly? ParseClock(string? hhmm) =>
        TimeOnly.TryParseExact(hhmm?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    /// <summary>
    /// The morning notification is due once the local clock passes the chosen
    /// time, once per local day (<paramref name="lastSentDate"/> is the local
    /// date it last went out).
    /// </summary>
    public static bool IsDue(DateTime localNow, TimeOnly sendAt, string? lastSentDate) =>
        TimeOnly.FromDateTime(localNow) >= sendAt
        && lastSentDate != DateOnly.FromDateTime(localNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"(Z|[+-]\d{2}:?\d{2})$", RegexOptions.IgnoreCase)]
    private static partial Regex HasOffset();
}
