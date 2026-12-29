using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Today.Api.Data;
using Today.Api.Middleware;
using Today.Api.Models;
using Today.Api.Services.Atrium;

namespace Today.Api.Services.Briefing;

/// <param name="Url">Where the item lives: a page of the app that owns it, or null when that app's address isn't known.</param>
public sealed record BriefingItem(string Title, string? Detail, string? When, string? Tone, string App, string AppTitle, string? Url);

/// <param name="Status">"ok"; "missing" when none of the apps it reads are set up; "unavailable" when reading failed.</param>
/// <param name="Notes">Short notes on the apps that aren't set up, so the person knows why something is absent.</param>
public sealed record BriefingSection(string Key, string Title, string Status, int Count, List<BriefingItem> Items, List<string> Notes);

public sealed record BriefingResult(string Date, string TimeZone, List<BriefingSection> Sections)
{
    public int Total => Sections.Where(s => s.Key != "activity").Sum(s => s.Count);
}

/// <summary>
/// One morning page built from the other Atrium apps' own databases, opened
/// read-only (see <see cref="SiblingDb"/>):
///   • due and overdue (next 14 days): every app's AtriumUpcoming table, plus
///     Money Manager's Bills and Warranties and Life Manager's Medicines;
///   • today's calendar and open follow-ups: Meeting Manager's CalendarEvents
///     and MeetingFollowUps;
///   • plants to water: Plant Doctor's Plants;
///   • people to catch up with and birthdays: People's AtriumUpcoming rows;
///   • since yesterday: finished jobs (ModuleJobs) in any app that keeps them.
/// Each section is read on its own: an app that isn't set up gives a short note,
/// a failure marks only that section unavailable, and the page always loads.
/// </summary>
public sealed class BriefingService
{
    public const int DueWindowDays = 14;
    public const int OverdueLookbackDays = 365;
    public const int BirthdayWindowDays = 7;
    private const int MaxItems = 20;
    private const int MaxText = 200;

    private readonly AppDbContext _db;
    private readonly AppLinks _links;
    private readonly ILogger<BriefingService> _logger;

    public BriefingService(AppDbContext db, AppLinks links, ILogger<BriefingService> logger)
    {
        _db = db; _links = links; _logger = logger;
    }

    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // ── Settings, summary cache ─────────────────────────────────────────────

    public Task<BriefingSettings?> GetSettingsAsync(string userId, CancellationToken ct = default) =>
        _db.BriefingSettings.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId, ct);

    /// <summary>The zone to use: the browser's (when valid), then the saved one, then UTC.</summary>
    public async Task<TimeZoneInfo> ResolveZoneAsync(string userId, string? tz, CancellationToken ct = default)
    {
        if (BriefingTime.FindZone(tz) is { } z) return z;
        return BriefingTime.FindZone((await GetSettingsAsync(userId, ct))?.TimeZone) ?? TimeZoneInfo.Utc;
    }

    public async Task<string?> CachedSummaryAsync(string userId, DateOnly day, CancellationToken ct = default) =>
        (await _db.BriefingSummaries.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId && s.Day == Day(day), ct))?.Summary;

    public async Task SaveSummaryAsync(string userId, DateOnly day, string summary, CancellationToken ct = default)
    {
        var row = await _db.BriefingSummaries.FirstOrDefaultAsync(s => s.UserId == userId && s.Day == Day(day), ct);
        if (row == null) _db.BriefingSummaries.Add(new BriefingSummary { UserId = userId, Day = Day(day), Summary = summary });
        else { row.Summary = summary; row.CreatedAt = DateTime.UtcNow; }
        await _db.SaveChangesAsync(ct);
    }

    // ── The briefing ─────────────────────────────────────────────────────────

    /// <summary>Raw item before its link is resolved; <paramref name="Sort"/> orders it within the section.</summary>
    private sealed record Raw(string Title, string? Detail, string? When, string? Tone, string App, string? Path, string Sort);

    /// <summary>What one app contributed to a section.</summary>
    private sealed record Part(SiblingState State, List<Raw> Items, string? Note);

    public async Task<BriefingResult> BuildAsync(string userId, TimeZoneInfo zone, DateTime utcNow, CancellationToken ct = default)
    {
        var email = await _db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(ct) ?? "";
        // AtriumUpcoming rows carry no account: they are the Atrium owner's (local mode, one owner per app).
        var isOwner = string.Equals(email, LocalMode.OwnerEmail, StringComparison.OrdinalIgnoreCase);
        var today = BriefingTime.LocalToday(utcNow, zone);
        var sinceUtc = BriefingTime.DayBoundsUtc(today.AddDays(-1), zone).StartUtc;

        var sections = new List<BriefingSection>
        {
            Section("due", "Due and overdue", () => Due(email, isOwner, today), byDate: true),
            Section("calendar", "Today's calendar", () => [Sibling("meeting-manager", "your calendar", email, (db, uid) => Calendar(db, uid, today, zone))]),
            Section("followups", "Open follow-ups", () => [Sibling("meeting-manager", "meeting follow-ups", email, (db, uid) => FollowUps(db, uid, today))]),
            Section("plants", "Plants to water", () => [Sibling("plant-doctor", "plants to water", email, (db, uid) => Plants(db, uid, today))]),
            Section("people", "People", () => [People(isOwner, today)]),
            Section("activity", "Since yesterday", () => Activity(email, sinceUtc, today, zone)),
        };
        return new BriefingResult(Day(today), zone.Id, sections);
    }

    private BriefingSection Section(string key, string title, Func<List<Part>> read, bool byDate = false)
    {
        try
        {
            var parts = read();
            var notes = parts.Where(p => p.Note != null).Select(p => p.Note!).Distinct().ToList();
            var ok = parts.Where(p => p.State == SiblingState.Ok).ToList();
            if (ok.Count == 0 && parts.Count > 0)
                return new BriefingSection(key, title, "missing", 0, [], notes);
            var items = ok.SelectMany(p => p.Items);
            // De-duplicate dated items: an app that writes AtriumUpcoming may list the same bill we also read directly.
            if (byDate) items = items.GroupBy(i => (i.App, i.Title.ToLowerInvariant(), i.Sort.Length >= 10 ? i.Sort[..10] : i.Sort)).Select(g => g.First());
            var list = items.OrderBy(i => i.Sort, StringComparer.Ordinal).ToList();
            var shown = list.Take(MaxItems).Select(i => new BriefingItem(i.Title, i.Detail, i.When, i.Tone, i.App, AtriumApps.TitleOf(i.App), _links.Url(i.App, i.Path))).ToList();
            return new BriefingSection(key, title, "ok", list.Count, shown, notes);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Briefing: {Section} unavailable", key);
            return new BriefingSection(key, title, "unavailable", 0, [], []);
        }
    }

    /// <summary>Reads one app's data for the person, mapping "no database / table / account" to a note.</summary>
    private Part Sibling(string slug, string what, string email, Func<SiblingDb, string, List<Raw>?> read)
    {
        var name = AtriumApps.TitleOf(slug);
        try
        {
            using var db = SiblingDb.Open(slug);
            if (db is null) return new Part(SiblingState.NoApp, [], $"{name} isn't set up yet, so {what} aren't shown.");
            var uid = db.UserIdFor(email);
            if (uid is null) return new Part(SiblingState.NoAccount, [], $"{name} has nothing for you yet, so {what} aren't shown.");
            var items = read(db, uid);
            return items is null
                ? new Part(SiblingState.NoApp, [], $"{name} isn't set up yet, so {what} aren't shown.")
                : new Part(SiblingState.Ok, items, null);
        }
        catch (SqliteException ex)
        {
            _logger.LogWarning(ex, "Briefing: couldn't read {App}", slug);
            return new Part(SiblingState.NoApp, [], $"{name} couldn't be read just now, so {what} aren't shown.");
        }
    }

    public static string When(int daysAway) => daysAway switch
    {
        < -1 => $"{-daysAway} days overdue",
        -1 => "1 day overdue",
        0 => "today",
        1 => "tomorrow",
        _ => $"in {daysAway} days",
    };

    private static string Tone(int daysAway) => daysAway < 0 ? "overdue" : daysAway == 0 ? "today" : daysAway <= 7 ? "soon" : "later";

    /// <summary>A stored date ("2026-12-29", "2026-12-29T00:00:00", "2026-12-29 10:00:00") as a day.</summary>
    public static DateOnly? ParseDay(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (v.Length >= 10 && DateOnly.TryParseExact(v[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        return DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? DateOnly.FromDateTime(dt) : null;
    }

    private static string? Clip(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : (s.Trim().Length > MaxText ? s.Trim()[..MaxText] + "…" : s.Trim());

    private static string Join(params string?[] parts) =>
        string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    // ── Due and overdue ─────────────────────────────────────────────────────

    private List<Part> Due(string email, bool isOwner, DateOnly today)
    {
        var parts = new List<Part>
        {
            Sibling("money-manager", "bills and warranties", email, (db, uid) => Bills(db, uid, today)),
            Sibling("life-manager", "medicine expiry dates", email, (db, uid) => Medicines(db, uid, today)),
        };
        if (isOwner)
            foreach (var slug in AtriumApps.SiblingSlugs().Where(s => s != "people"))
            {
                var part = Upcoming(slug, today, excludeSource: "people", d => d >= today.AddDays(-OverdueLookbackDays) && d <= today.AddDays(DueWindowDays));
                if (part != null) parts.Add(part);
            }
        return parts;
    }

    private Raw DueItem(string app, string title, string? detail, DateOnly date, DateOnly today, string? path) =>
        new(Clip(title) ?? "Untitled", Clip(detail), When(date.DayNumber - today.DayNumber), Tone(date.DayNumber - today.DayNumber), app, path, Day(date));

    private List<Raw>? Bills(SiblingDb db, string uid, DateOnly today)
    {
        var bills = db.Has("Bills", "Id", "UserId", "Biller", "DueDate");
        var warranties = db.Has("Warranties", "Id", "UserId", "Product", "ExpiryDate");
        if (!bills && !warranties) return null;
        var items = new List<Raw>();
        if (bills)
        {
            var cols = db.Columns("Bills")!;
            string Col(string c) => cols.Contains(c) ? $"\"{c}\"" : "NULL";
            using var cmd = db.Command($"SELECT \"Id\", \"Biller\", \"DueDate\", {Col("Amount")}, {Col("Currency")}, {Col("Recurring")}, {Col("Category")} FROM \"Bills\" WHERE \"UserId\" = $u AND \"DueDate\" IS NOT NULL AND \"DueDate\" <> '' LIMIT 2000", ("$u", uid));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (ParseDay(SiblingDb.Text(r, 2)) is not { } due || !InWindow(due, today)) continue;
                var amount = r.IsDBNull(3) ? null : $"{SiblingDb.Text(r, 4)}{Convert.ToDouble(r.GetValue(3), CultureInfo.InvariantCulture).ToString("0.00", CultureInfo.InvariantCulture)}";
                items.Add(DueItem("money-manager", SiblingDb.Text(r, 1) ?? "Bill", Join("bill", amount, SiblingDb.Text(r, 5), SiblingDb.Text(r, 6)), due, today, "/bills"));
            }
        }
        if (warranties)
        {
            var cols = db.Columns("Warranties")!;
            string Col(string c) => cols.Contains(c) ? $"\"{c}\"" : "NULL";
            using var cmd = db.Command($"SELECT \"Id\", \"Product\", \"ExpiryDate\", {Col("Brand")}, {Col("Retailer")} FROM \"Warranties\" WHERE \"UserId\" = $u AND \"ExpiryDate\" IS NOT NULL AND \"ExpiryDate\" <> '' LIMIT 2000", ("$u", uid));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (ParseDay(SiblingDb.Text(r, 2)) is not { } exp || !InWindow(exp, today)) continue;
                items.Add(DueItem("money-manager", SiblingDb.Text(r, 1) ?? "Warranty", Join("warranty ends", SiblingDb.Text(r, 3), SiblingDb.Text(r, 4)), exp, today, "/warranty"));
            }
        }
        return items;
    }

    private List<Raw>? Medicines(SiblingDb db, string uid, DateOnly today)
    {
        if (!db.Has("Medicines", "Id", "UserId", "Name", "ExpiryDate")) return null;
        var cols = db.Columns("Medicines")!;
        string Col(string c) => cols.Contains(c) ? $"\"{c}\"" : "NULL";
        var items = new List<Raw>();
        using var cmd = db.Command($"SELECT \"Id\", \"Name\", \"ExpiryDate\", {Col("Strength")} FROM \"Medicines\" WHERE \"UserId\" = $u AND \"ExpiryDate\" IS NOT NULL AND \"ExpiryDate\" <> '' LIMIT 2000", ("$u", uid));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (ParseDay(SiblingDb.Text(r, 2)) is not { } exp || !InWindow(exp, today)) continue;
            items.Add(DueItem("life-manager", SiblingDb.Text(r, 1) ?? "Medicine", Join("medicine expires", SiblingDb.Text(r, 3)), exp, today, "/medicine"));
        }
        return items;
    }

    private static bool InWindow(DateOnly d, DateOnly today) =>
        d >= today.AddDays(-OverdueLookbackDays) && d <= today.AddDays(DueWindowDays);

    /// <summary>
    /// One app's AtriumUpcoming rows (the suite's shared list of dated items),
    /// or null when that app doesn't keep one. Read for the Atrium owner only.
    /// </summary>
    private Part? Upcoming(string slug, DateOnly today, string? excludeSource, Func<DateOnly, bool> keep, string? onlySource = null)
    {
        try
        {
            using var db = SiblingDb.Open(slug);
            if (db is null || !db.Has("AtriumUpcoming", "Source", "ItemId", "Title", "Date")) return null;
            var cols = db.Columns("AtriumUpcoming")!;
            string Col(string c) => cols.Contains(c) ? $"\"{c}\"" : "NULL";
            using var cmd = db.Command($"SELECT \"Source\", \"ItemId\", \"Title\", {Col("Detail")}, \"Date\", {Col("Route")} FROM \"AtriumUpcoming\" " +
                "WHERE \"Date\" >= $lo AND \"Date\" <= $hi ORDER BY \"Date\" LIMIT 2000",
                ("$lo", Day(today.AddDays(-OverdueLookbackDays))), ("$hi", Day(today.AddDays(DueWindowDays))));
            var items = new List<Raw>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var source = SiblingDb.Text(r, 0) ?? "";
                if (excludeSource != null && string.Equals(source, excludeSource, StringComparison.OrdinalIgnoreCase)) continue;
                if (onlySource != null && !string.Equals(source, onlySource, StringComparison.OrdinalIgnoreCase)) continue;
                if (ParseDay(SiblingDb.Text(r, 4)) is not { } date || !keep(date)) continue;
                items.Add(DueItem(slug, SiblingDb.Text(r, 2) ?? "Untitled", SiblingDb.Text(r, 3), date, today, SiblingDb.Text(r, 5)) with { Sort = Day(date) + "|" + SiblingDb.Text(r, 1) });
            }
            return new Part(SiblingState.Ok, items, null);
        }
        catch (SqliteException ex)
        {
            _logger.LogWarning(ex, "Briefing: couldn't read {App}'s upcoming list", slug);
            return new Part(SiblingState.NoApp, [], $"{AtriumApps.TitleOf(slug)} couldn't be read just now.");
        }
    }

    // ── Meeting Manager ─────────────────────────────────────────────────────

    private static List<Raw>? Calendar(SiblingDb db, string uid, DateOnly today, TimeZoneInfo zone)
    {
        if (!db.Has("CalendarEvents", "Id", "UserId", "Title", "StartDateTime", "EndDateTime")) return null;
        var cols = db.Columns("CalendarEvents")!;
        string Col(string c) => cols.Contains(c) ? $"\"{c}\"" : "NULL";
        // A loose text window (ISO strings sort by date), then the exact test.
        using var cmd = db.Command($"SELECT \"Id\", \"Title\", {Col("Location")}, {Col("MeetingLink")}, \"StartDateTime\", \"EndDateTime\", {Col("Timezone")}, {Col("IsAllDay")} " +
            "FROM \"CalendarEvents\" WHERE \"UserId\" = $u AND \"StartDateTime\" < $hi AND \"EndDateTime\" >= $lo ORDER BY \"StartDateTime\" LIMIT 500",
            ("$u", uid), ("$lo", Day(today.AddDays(-2))), ("$hi", Day(today.AddDays(2))));
        var items = new List<Raw>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            string? start = SiblingDb.Text(r, 4), end = SiblingDb.Text(r, 5), tz = SiblingDb.Text(r, 6);
            var allDay = !r.IsDBNull(7) && Convert.ToInt64(r.GetValue(7), CultureInfo.InvariantCulture) != 0;
            if (!BriefingTime.OnDay(start, end, tz, allDay, today, zone)) continue;
            var when = "all day";
            var sort = "00:00";
            if (!allDay && BriefingTime.ParseEventInstant(start, tz) is { } s)
            {
                var local = TimeZoneInfo.ConvertTimeFromUtc(s, zone);
                when = DateOnly.FromDateTime(local) < today ? "continues" : local.ToString("HH:mm", CultureInfo.InvariantCulture);
                sort = DateOnly.FromDateTime(local) < today ? "00:01" : when;
            }
            var detail = Clip(SiblingDb.Text(r, 2)) ?? (string.IsNullOrWhiteSpace(SiblingDb.Text(r, 3)) ? null : "online");
            items.Add(new Raw(Clip(SiblingDb.Text(r, 1)) ?? "(No title)", detail, when, null, "meeting-manager", "/calendar", sort + "|" + SiblingDb.Text(r, 0)));
        }
        return items;
    }

    private static readonly string[] ClosedFollowUp = ["done", "dismissed", "cancelled", "completed"];

    private static List<Raw>? FollowUps(SiblingDb db, string uid, DateOnly today)
    {
        if (!db.Has("MeetingFollowUps", "Id", "UserId", "Title", "Status")) return null;
        var cols = db.Columns("MeetingFollowUps")!;
        string Col(string c) => cols.Contains(c) ? $"\"{c}\"" : "NULL";
        using var cmd = db.Command($"SELECT \"Id\", \"Title\", {Col("Owner")}, {Col("DueDate")}, {Col("FollowUpType")}, \"Status\" FROM \"MeetingFollowUps\" " +
            "WHERE \"UserId\" = $u ORDER BY \"Id\" DESC LIMIT 500", ("$u", uid));
        var items = new List<Raw>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (ClosedFollowUp.Contains((SiblingDb.Text(r, 5) ?? "").ToLowerInvariant())) continue;
            var due = ParseDay(SiblingDb.Text(r, 3));
            var detail = Join(SiblingDb.Text(r, 4) == "question" ? "open question" : null, SiblingDb.Text(r, 2));
            items.Add(new Raw(Clip(SiblingDb.Text(r, 1)) ?? "Follow-up", Clip(detail.Length == 0 ? null : detail),
                due is { } d ? When(d.DayNumber - today.DayNumber) : null,
                due is { } d2 ? (d2 < today ? "overdue" : d2 == today ? "today" : null) : null,
                "meeting-manager", "/calendar/follow-ups", (due is { } d3 ? Day(d3) : "9999") + "|" + SiblingDb.Text(r, 0)!.PadLeft(10, '0')));
        }
        return items;
    }

    // ── Plant Doctor ────────────────────────────────────────────────────────

    private static List<Raw>? Plants(SiblingDb db, string uid, DateOnly today)
    {
        if (!db.Has("Plants", "Id", "UserId", "WaterEveryDays", "LastWatered")) return null;
        var cols = db.Columns("Plants")!;
        string Col(string c) => cols.Contains(c) ? $"\"{c}\"" : "NULL";
        using var cmd = db.Command($"SELECT \"Id\", {Col("Name")}, {Col("Nickname")}, \"WaterEveryDays\", \"LastWatered\" FROM \"Plants\" " +
            "WHERE \"UserId\" = $u AND \"WaterEveryDays\" IS NOT NULL AND \"WaterEveryDays\" > 0 LIMIT 1000", ("$u", uid));
        var items = new List<Raw>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var name = Clip(SiblingDb.Text(r, 2)) ?? Clip(SiblingDb.Text(r, 1)) ?? "A plant";
            var every = Convert.ToInt32(r.GetValue(3), CultureInfo.InvariantCulture);
            var last = ParseDay(SiblingDb.Text(r, 4));
            if (last is null) { items.Add(new Raw(name, "no watering logged yet", "now", "soon", "plant-doctor", "/plant-doctor", "0000|" + name)); continue; }
            var next = last.Value.AddDays(every);
            if (next > today) continue;
            var late = today.DayNumber - next.DayNumber;
            items.Add(new Raw(name, $"every {every} days · last {Day(last.Value)}", late == 0 ? "today" : When(-late),
                late == 0 ? "today" : "overdue", "plant-doctor", "/plant-doctor", Day(next) + "|" + name));
        }
        return items;
    }

    // ── People ──────────────────────────────────────────────────────────────

    /// <summary>
    /// People writes its catch-ups and birthdays into its own AtriumUpcoming
    /// (Source "people", ItemId "&lt;id&gt;:reconnect" or "&lt;id&gt;:birthday"). Catch-ups
    /// show once due; birthdays in the coming week.
    /// </summary>
    private Part People(bool isOwner, DateOnly today)
    {
        const string what = "catch-ups and birthdays";
        if (!isOwner) return new Part(SiblingState.NoAccount, [], $"People shares {what} with Atrium's owner account only.");
        var part = Upcoming("people", today, excludeSource: null,
            d => d <= today.AddDays(BirthdayWindowDays), onlySource: "people");
        if (part is null) return new Part(SiblingState.NoApp, [], $"People isn't set up yet, so {what} aren't shown.");
        if (part.State != SiblingState.Ok) return part;
        var items = new List<Raw>();
        foreach (var i in part.Items)
        {
            var date = DateOnly.ParseExact(i.Sort[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var away = date.DayNumber - today.DayNumber;
            var birthday = i.Sort.EndsWith(":birthday", StringComparison.Ordinal);
            if (birthday)
            {
                if (away < 0) continue;   // passed; People moves it to next year on its next refresh
                items.Add(i with { When = When(away), Tone = away == 0 ? "today" : "soon", Sort = "0|" + i.Sort });
            }
            else if (away <= 0)
                items.Add(i with { When = away == 0 ? "due today" : $"due {-away} days ago", Tone = null, Sort = "1|" + i.Sort });
        }
        return part with { Items = items };
    }

    // ── Since yesterday ─────────────────────────────────────────────────────

    /// <summary>Finished jobs in any app that logs them (ModuleJobs), the closest thing the apps have to notifications.</summary>
    private List<Part> Activity(string email, DateTime sinceUtc, DateOnly today, TimeZoneInfo zone)
    {
        var parts = new List<Part>();
        foreach (var slug in AtriumApps.SiblingSlugs())
        {
            var part = Sibling(slug, "its activity", email, (db, uid) =>
            {
                if (!db.Has("ModuleJobs", "Id", "UserId", "Title", "Status", "CreatedAt")) return [];
                var cols = db.Columns("ModuleJobs")!;
                string Col(string c) => cols.Contains(c) ? $"\"{c}\"" : "NULL";
                using var cmd = db.Command($"SELECT \"Id\", \"Title\", {Col("Module")}, \"Status\", \"CreatedAt\", {Col("CompletedAt")} FROM \"ModuleJobs\" " +
                    "WHERE \"UserId\" = $u AND \"Status\" <> 'running' AND \"CreatedAt\" >= $since ORDER BY \"Id\" DESC LIMIT 100",
                    ("$u", uid), ("$since", sinceUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
                var items = new List<Raw>();
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var atText = SiblingDb.Text(r, 5) ?? SiblingDb.Text(r, 4);
                    if (!DateTime.TryParse(atText, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)) continue;
                    var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), zone);
                    var failed = string.Equals(SiblingDb.Text(r, 3), "failed", StringComparison.OrdinalIgnoreCase);
                    items.Add(new Raw(Clip(SiblingDb.Text(r, 1)) ?? "Finished", failed ? "failed" : null,
                        DateOnly.FromDateTime(local) == today ? local.ToString("HH:mm", CultureInfo.InvariantCulture) : "yesterday",
                        failed ? "overdue" : null, slug, null, (99999999999L - local.Ticks / TimeSpan.TicksPerSecond).ToString("D12", CultureInfo.InvariantCulture)));
                }
                return items;
            });
            // An app without an account for this person, or without a job log, just has no news.
            parts.Add(part.State == SiblingState.Ok ? part : part with { State = SiblingState.Ok, Note = null });
        }
        return parts;
    }

    // ── Text forms ──────────────────────────────────────────────────────────

    /// <summary>The briefing as plain text, the input for the AI summary.</summary>
    public static string AsText(BriefingResult b)
    {
        var sb = new StringBuilder($"Date: {b.Date}\n");
        foreach (var s in b.Sections.Where(s => s.Status == "ok"))
        {
            sb.Append($"\n{s.Title} ({s.Count}):\n");
            if (s.Count == 0) sb.Append("- nothing\n");
            foreach (var i in s.Items.Take(10))
                sb.Append("- ").Append(i.Title)
                  .Append(i.When is { } w ? $" ({w})" : "")
                  .Append(i.Detail is { } d ? $" — {d}" : "").Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>A one-line headline for the notification, e.g. "3 due, 2 meetings, 1 plant to water".</summary>
    public static string Headline(BriefingResult b)
    {
        int C(string key) => b.Sections.FirstOrDefault(s => s.Key == key && s.Status == "ok")?.Count ?? 0;
        static string P(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        var parts = new List<string>();
        if (C("due") > 0) parts.Add($"{C("due")} due");
        if (C("calendar") > 0) parts.Add(P(C("calendar"), "meeting", "meetings"));
        if (C("plants") > 0) parts.Add(P(C("plants"), "plant to water", "plants to water"));
        if (C("followups") > 0) parts.Add(P(C("followups"), "follow-up", "follow-ups"));
        if (C("people") > 0) parts.Add(P(C("people"), "people reminder", "people reminders"));
        return parts.Count == 0 ? "Nothing needs you today" : string.Join(", ", parts);
    }
}
