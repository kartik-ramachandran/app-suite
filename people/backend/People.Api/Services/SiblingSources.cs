using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using People.Api.Services.Atrium;

namespace People.Api.Services;

/// <summary>
/// What People reads from the other Atrium apps, always read-only (see
/// <see cref="SiblingDb"/>): Meeting Manager's calendar events and meeting
/// notes (their attendees), and Life Manager's relationships. Card Scanner keeps
/// no cards (it reads one and hands it back), so cards come in through the photo
/// scan and the vCard paste here instead. Rows are matched to the person by
/// their email in that app's Users table. A missing database, table or column
/// gives null: "that app isn't set up".
/// </summary>
public sealed class SiblingSources
{
    public sealed record Attendee(string Email, string? Name);
    public sealed record Meeting(int Id, string Kind, string Title, DateOnly Date, string Path, List<Attendee> Attendees);
    public sealed record Relationship(string Name, string? Circle, string? LastContactedAt, string? Notes);

    private readonly ILogger<SiblingSources> _logger;
    public SiblingSources(ILogger<SiblingSources> logger) => _logger = logger;

    /// <summary>The person's meetings from the last two years and the next month, or null when Meeting Manager isn't set up for them.</summary>
    public List<Meeting>? Meetings(string email)
    {
        try
        {
            using var db = SiblingDb.Open("meeting-manager");
            if (db?.UserIdFor(email) is not { } uid) return null;
            var events = db.Has("CalendarEvents", "Id", "UserId", "Title", "StartDateTime", "AttendeesJson");
            var workspaces = db.Has("MeetingWorkspaces", "Id", "UserId", "EventTitle", "EventStart", "AttendeesJson");
            if (!events && !workspaces) return null;
            var meetings = new List<Meeting>();
            var cutoff = DateTime.UtcNow.AddDays(-730).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var until = DateTime.UtcNow.AddDays(31).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (events)
            {
                using var cmd = db.Command("SELECT \"Id\", \"Title\", \"StartDateTime\", \"AttendeesJson\" FROM \"CalendarEvents\" " +
                    "WHERE \"UserId\" = $u AND \"StartDateTime\" >= $from AND \"StartDateTime\" <= $to ORDER BY \"StartDateTime\" DESC LIMIT 5000",
                    ("$u", uid), ("$from", cutoff), ("$to", until));
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    if (PeopleLogic.ParseDay(SiblingDb.Text(r, 2)) is { } d)
                        meetings.Add(new Meeting(r.GetInt32(0), "calendar", Title(SiblingDb.Text(r, 1), "Meeting"), d, "/calendar", ParseAttendees(SiblingDb.Text(r, 3))));
            }
            if (workspaces)
            {
                using var cmd = db.Command("SELECT \"Id\", \"EventTitle\", \"EventStart\", \"AttendeesJson\" FROM \"MeetingWorkspaces\" " +
                    "WHERE \"UserId\" = $u ORDER BY \"Id\" DESC LIMIT 2000", ("$u", uid));
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    if (PeopleLogic.ParseDay(SiblingDb.Text(r, 2)) is { } d)
                        meetings.Add(new Meeting(r.GetInt32(0), "meeting-notes", Title(SiblingDb.Text(r, 1), "Meeting notes"), d,
                            $"/calendar/meeting/{r.GetInt32(0)}", ParseAttendees(SiblingDb.Text(r, 3))));
            }
            return meetings;
        }
        catch (SqliteException ex)
        {
            _logger.LogWarning(ex, "People: Meeting Manager couldn't be read");
            return null;
        }
    }

    /// <summary>Life Manager's relationships for the person, or null when it isn't set up for them.</summary>
    public List<Relationship>? Relationships(string email)
    {
        try
        {
            using var db = SiblingDb.Open("life-manager");
            if (db?.UserIdFor(email) is not { } uid || !db.Has("LifeRelationships", "UserId", "Name")) return null;
            var cols = db.Columns("LifeRelationships")!;
            string Col(string c) => cols.Contains(c) ? $"\"{c}\"" : "NULL";
            using var cmd = db.Command($"SELECT \"Name\", {Col("Circle")}, {Col("LastContactedAt")}, {Col("Notes")} FROM \"LifeRelationships\" " +
                "WHERE \"UserId\" = $u ORDER BY \"Name\" LIMIT 5000", ("$u", uid));
            var list = new List<Relationship>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new Relationship(SiblingDb.Text(r, 0) ?? "", SiblingDb.Text(r, 1), SiblingDb.Text(r, 2), SiblingDb.Text(r, 3)));
            return list;
        }
        catch (SqliteException ex)
        {
            _logger.LogWarning(ex, "People: Life Manager couldn't be read");
            return null;
        }
    }

    private static string Title(string? t, string fallback)
    {
        if (string.IsNullOrWhiteSpace(t)) return fallback;
        t = t.Trim();
        return t.Length > 200 ? t[..200] + "…" : t;
    }

    /// <summary>Attendee lists are stored as JSON arrays of {Name, Email} (any casing) or plain addresses.</summary>
    public static List<Attendee> ParseAttendees(string? json)
    {
        var list = new List<Attendee>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var a in doc.RootElement.EnumerateArray())
            {
                string? email = null, name = null;
                if (a.ValueKind == JsonValueKind.String) email = a.GetString();
                else if (a.ValueKind == JsonValueKind.Object)
                    foreach (var prop in a.EnumerateObject())
                    {
                        if (prop.Value.ValueKind != JsonValueKind.String) continue;
                        if (prop.Name.Equals("email", StringComparison.OrdinalIgnoreCase)) email = prop.Value.GetString();
                        else if (prop.Name.Equals("name", StringComparison.OrdinalIgnoreCase) || prop.Name.Equals("displayName", StringComparison.OrdinalIgnoreCase)) name = prop.Value.GetString();
                    }
                if (PeopleLogic.NormaliseEmail(email) is { } e) list.Add(new Attendee(e, string.IsNullOrWhiteSpace(name) ? null : name.Trim()));
            }
        }
        catch (JsonException) { /* a malformed list just has no attendees */ }
        return list;
    }
}
