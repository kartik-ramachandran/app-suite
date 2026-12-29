using System.Globalization;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using People.Api.Data;
using People.Api.Models;
using People.Api.Services;
using People.Api.Services.Atrium;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace People.Tests;

/// <summary>
/// People on a temp SQLite file, with APP_DATA_DIR in a temp Atrium data root
/// that also holds fixture databases for Life Manager and Meeting Manager.
/// </summary>
public sealed class PeopleFactory : WebApplicationFactory<Program>
{
    public const string OwnerEmail = "owner@local.invalid";
    public const string SiblingOwnerId = "sib-owner";
    private const string JwtKey = "test-key-test-key-test-key-test-key-0123456789";
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "people-tests-" + Guid.NewGuid().ToString("N"));
    public string OwnDir => Path.Combine(Root, "people");
    public string OwnDb => Path.Combine(OwnDir, "app.db");
    private string ConnectionString => $"Data Source={OwnDb};Pooling=False";
    public static string Day(int offset) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public PeopleFactory()
    {
        Directory.CreateDirectory(OwnDir);
        // Read while Program builds its services, before the factory's own configuration applies.
        Environment.SetEnvironmentVariable("APP_DATA_DIR", OwnDir);
        Environment.SetEnvironmentVariable("Jwt__Key", JwtKey);
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", ConnectionString);
        Fixtures.Build(Root);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = ConnectionString,
            ["Jwt:Key"] = JwtKey,
            ["LocalMode:Enabled"] = "false",
            ["Anthropic:ApiKey"] = "", ["AzureOpenAI:Endpoint"] = "", ["AzureOpenAI:ApiKey"] = "",
            ["OpenAI:ApiKey"] = "", ["Ollama:Enabled"] = "false",
        }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<AppLinks>();
            services.AddSingleton(new AppLinks { IsListening = _ => false });
            // The hourly refresher is exercised directly; don't let it race the tests.
            services.RemoveAll<Microsoft.Extensions.Hosting.IHostedService>();
        });
    }

    public HttpClient ClientFor(string email, out string userId)
    {
        var client = CreateClient();
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = db.Users.FirstOrDefault(u => u.Email == email);
        if (user == null)
        {
            user = new User { Email = email, Name = email.Split('@')[0], CreatedAt = DateTime.UtcNow, LastLoginAt = DateTime.UtcNow };
            db.Users.Add(user);
            db.SaveChanges();
        }
        userId = user.Id;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", scope.ServiceProvider.GetRequiredService<IAuthService>().GenerateJwtToken(user));
        return client;
    }

    /// <summary>People's own AtriumUpcoming rows, read straight from its database file.</summary>
    public List<(string ItemId, string Title, string Date, string Route)> UpcomingRows()
    {
        using var conn = new SqliteConnection($"Data Source={OwnDb};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT ItemId, Title, Date, Route FROM AtriumUpcoming WHERE Source = 'people' ORDER BY ItemId";
        using var r = cmd.ExecuteReader();
        var list = new List<(string, string, string, string)>();
        while (r.Read()) list.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)));
        return list;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Fixture databases shaped like the real apps' tables (columns checked against each app's own code).</summary>
public static class Fixtures
{
    public static void Exec(string dbPath, params string[] sql)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();
        foreach (var s in sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = s;
            cmd.ExecuteNonQuery();
        }
    }

    public static string Db(string root, string slug) => Path.Combine(root, slug, "app.db");

    private const string Users = "CREATE TABLE Users (Id TEXT PRIMARY KEY, Email TEXT NOT NULL, Name TEXT); " +
        "INSERT INTO Users VALUES ('sib-owner', 'owner@local.invalid', 'Owner'), ('someone-else', 'other@example.com', 'Other');";

    public static void Build(string root)
    {
        // Life Manager: LifeRelationships (EF entity LifeRelationship; dates as EF writes them).
        Exec(Db(root, "life-manager"), Users,
            "CREATE TABLE LifeRelationships (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, Name TEXT NOT NULL, Circle TEXT, LastContactedAt TEXT, Importance INTEGER NOT NULL, Notes TEXT NOT NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL)",
            $"INSERT INTO LifeRelationships (UserId, Name, Circle, LastContactedAt, Importance, Notes, CreatedAt, UpdatedAt) VALUES ('sib-owner', 'Ana Lopez', 'Family', '{PeopleFactory.Day(-20)} 09:00:00', 5, 'Sister', '', '')",
            "INSERT INTO LifeRelationships (UserId, Name, Circle, LastContactedAt, Importance, Notes, CreatedAt, UpdatedAt) VALUES ('sib-owner', 'Ben Okafor', 'Friends', NULL, 5, '', '', '')",
            "INSERT INTO LifeRelationships (UserId, Name, Circle, LastContactedAt, Importance, Notes, CreatedAt, UpdatedAt) VALUES ('someone-else', 'Not Mine', 'Work', NULL, 5, '', '', '')");

        // Meeting Manager: CalendarEvents and MeetingWorkspaces with attendee lists ({Name, Email, …}).
        string Event(string title, int dayOffset, string attendees) =>
            $"INSERT INTO CalendarEvents (UserId, CalendarConnectionId, Provider, ProviderEventId, Title, StartDateTime, EndDateTime, AttendeesJson) VALUES ('sib-owner', 1, 'google', '{Guid.NewGuid():N}', '{title}', '{PeopleFactory.Day(dayOffset)}T10:00:00Z', '{PeopleFactory.Day(dayOffset)}T11:00:00Z', '{attendees}')";
        Exec(Db(root, "meeting-manager"), Users,
            "CREATE TABLE CalendarEvents (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, CalendarConnectionId INTEGER NOT NULL, Provider TEXT NOT NULL, ProviderEventId TEXT NOT NULL, Title TEXT NOT NULL DEFAULT '', Description TEXT, Location TEXT, MeetingLink TEXT, StartDateTime TEXT NOT NULL, EndDateTime TEXT NOT NULL, Timezone TEXT NOT NULL DEFAULT 'UTC', OrganizerEmail TEXT, OrganizerName TEXT, BusyStatus TEXT NOT NULL DEFAULT 'busy', IsAllDay INTEGER NOT NULL DEFAULT 0, IsRecurring INTEGER NOT NULL DEFAULT 0, AttendeesJson TEXT NOT NULL DEFAULT '[]', RawPayloadJson TEXT, LastSyncedAt TEXT)",
            Event("Planning", -3, """[{"Name":"Ana Lopez","Email":"ANA@example.com","ResponseStatus":"accepted","IsOrganizer":false},{"Name":"Owner","Email":"owner@local.invalid","ResponseStatus":"accepted","IsOrganizer":true}]"""),
            Event("Kickoff", -10, """[{"Name":"Cara Diaz","Email":"cara@example.com"},{"Name":"Room 4","Email":"room4@resource.calendar.google.com"}]"""),
            Event("Future sync", 5, """[{"Name":"Cara Diaz","Email":"cara@example.com"}]"""),
            "CREATE TABLE MeetingWorkspaces (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, CalendarEventId INTEGER, ProviderEventId TEXT, EventTitle TEXT NOT NULL DEFAULT '', EventStart TEXT, EventEnd TEXT, AttendeesJson TEXT NOT NULL DEFAULT '[]', Objective TEXT, PrepPackJson TEXT, Notes TEXT, Summary TEXT, DecisionsJson TEXT NOT NULL DEFAULT '[]', RisksJson TEXT NOT NULL DEFAULT '[]', FollowUpDraft TEXT, ActionsJson TEXT NOT NULL DEFAULT '[]', CreatedAt TEXT, UpdatedAt TEXT)",
            $"INSERT INTO MeetingWorkspaces (UserId, EventTitle, EventStart, AttendeesJson) VALUES ('sib-owner', 'Retro notes', '{PeopleFactory.Day(-1)}T15:00:00Z', '[{{\"Name\":\"Dev Patel\",\"Email\":\"dev@example.com\"}}]')");
    }
}
