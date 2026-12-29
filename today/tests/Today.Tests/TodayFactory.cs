using System.Globalization;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Today.Api.Data;
using Today.Api.Models;
using Today.Api.Services;
using Today.Api.Services.Atrium;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Today.Tests;

/// <summary>
/// Today on a temp SQLite file, with APP_DATA_DIR in a temp Atrium data root
/// that also holds fixture databases for the sibling apps it reads.
/// </summary>
public sealed class TodayFactory : WebApplicationFactory<Program>
{
    public const string OwnerEmail = "owner@local.invalid";
    public const string SiblingOwnerId = "sib-owner";
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "today-tests-" + Guid.NewGuid().ToString("N"));
    public string OwnDir => Path.Combine(Root, "today");
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    public static string Day(int offset) => Today.AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private const string JwtKey = "test-key-test-key-test-key-test-key-0123456789";
    private string ConnectionString => $"Data Source={Path.Combine(OwnDir, "app.db")};Pooling=False";

    public TodayFactory()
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
        });
    }

    /// <summary>A signed-in client for a user created directly in Today's database.</summary>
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
        var token = scope.ServiceProvider.GetRequiredService<IAuthService>().GenerateJwtToken(user);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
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

    private static string Users(string id = TodayFactory.SiblingOwnerId) =>
        $"CREATE TABLE Users (Id TEXT PRIMARY KEY, Email TEXT NOT NULL, Name TEXT); INSERT INTO Users VALUES ('{id}', '{TodayFactory.OwnerEmail}', 'Owner'), ('someone-else', 'other@example.com', 'Other');";

    private static string D(int offset) => TodayFactory.Day(offset);

    public static string Db(string root, string slug) => Path.Combine(root, slug, "app.db");

    public static void Build(string root)
    {
        // Money Manager: Bills and Warranties (Data/SchemaStatements.cs).
        Exec(Db(root, "money-manager"), Users(),
            "CREATE TABLE Bills (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, Biller TEXT, Category TEXT, Amount REAL, Currency TEXT, DueDate TEXT, Recurring TEXT, Notes TEXT, CreatedAt TEXT)",
            $"INSERT INTO Bills (UserId, Biller, Amount, Currency, DueDate, Recurring) VALUES ('{TodayFactory.SiblingOwnerId}', 'Power Co', 120.5, '$', '{D(3)}', 'monthly')",
            $"INSERT INTO Bills (UserId, Biller, DueDate) VALUES ('{TodayFactory.SiblingOwnerId}', 'Water', '{D(-2)}T00:00:00')",
            $"INSERT INTO Bills (UserId, Biller, DueDate) VALUES ('{TodayFactory.SiblingOwnerId}', 'Far away', '{D(40)}')",
            $"INSERT INTO Bills (UserId, Biller, DueDate) VALUES ('someone-else', 'Not mine', '{D(1)}')",
            "CREATE TABLE Warranties (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, Product TEXT, Brand TEXT, Retailer TEXT, PurchaseDate TEXT, WarrantyMonths INTEGER, ExpiryDate TEXT, Notes TEXT, ImageData TEXT, CreatedAt TEXT)",
            $"INSERT INTO Warranties (UserId, Product, Brand, ExpiryDate) VALUES ('{TodayFactory.SiblingOwnerId}', 'Fridge', 'Coolco', '{D(10)}')",
            // An app that adopted AtriumUpcoming and lists the same bill: shown once.
            "CREATE TABLE AtriumUpcoming (Id INTEGER PRIMARY KEY, Source TEXT, ItemId TEXT, Title TEXT, Detail TEXT NULL, Date TEXT, Route TEXT, UpdatedAt TEXT)",
            $"INSERT INTO AtriumUpcoming (Source, ItemId, Title, Detail, Date, Route, UpdatedAt) VALUES ('bill', '1', 'Power Co', 'bill', '{D(3)}', '/bills', '')");

        // Life Manager: Medicines.
        Exec(Db(root, "life-manager"), Users(),
            "CREATE TABLE Medicines (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, Name TEXT, Form TEXT, Strength TEXT, Purpose TEXT, ExpiryDate TEXT, Notes TEXT, ImageData TEXT, CreatedAt TEXT)",
            $"INSERT INTO Medicines (UserId, Name, Strength, ExpiryDate) VALUES ('{TodayFactory.SiblingOwnerId}', 'Ibuprofen', '200mg', '{D(0)}')");

        // Plant Doctor: Plants.
        Exec(Db(root, "plant-doctor"), Users(),
            "CREATE TABLE Plants (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, Name TEXT, Nickname TEXT, Species TEXT, Health TEXT, Diagnosis TEXT, Light TEXT, CareTips TEXT, WaterEveryDays INTEGER, LastWatered TEXT, ImageData TEXT, CreatedAt TEXT)",
            $"INSERT INTO Plants (UserId, Name, Nickname, WaterEveryDays, LastWatered) VALUES ('{TodayFactory.SiblingOwnerId}', 'Monstera', 'Monty', 3, '{D(-5)}')",
            $"INSERT INTO Plants (UserId, Name, WaterEveryDays, LastWatered) VALUES ('{TodayFactory.SiblingOwnerId}', 'Cactus', 30, '{D(-1)}')");

        // Meeting Manager: CalendarEvents and MeetingFollowUps.
        var now = DateTime.UtcNow;
        string Iso(DateTime t) => t.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var startToday = DateTime.SpecifyKind(now.Date.AddHours(Math.Min(now.Hour + 1, 22)), DateTimeKind.Utc);
        Exec(Db(root, "meeting-manager"), Users(),
            "CREATE TABLE CalendarEvents (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, CalendarConnectionId INTEGER NOT NULL, Provider TEXT NOT NULL, ProviderEventId TEXT NOT NULL, Title TEXT NOT NULL DEFAULT '', Description TEXT, Location TEXT, MeetingLink TEXT, StartDateTime TEXT NOT NULL, EndDateTime TEXT NOT NULL, Timezone TEXT NOT NULL DEFAULT 'UTC', OrganizerEmail TEXT, OrganizerName TEXT, BusyStatus TEXT NOT NULL DEFAULT 'busy', IsAllDay INTEGER NOT NULL DEFAULT 0, IsRecurring INTEGER NOT NULL DEFAULT 0, AttendeesJson TEXT NOT NULL DEFAULT '[]', RawPayloadJson TEXT, LastSyncedAt TEXT)",
            $"INSERT INTO CalendarEvents (UserId, CalendarConnectionId, Provider, ProviderEventId, Title, Location, StartDateTime, EndDateTime) VALUES ('{TodayFactory.SiblingOwnerId}', 1, 'google', 'e1', 'Design review', 'Room 4', '{Iso(startToday)}', '{Iso(startToday.AddMinutes(30))}')",
            $"INSERT INTO CalendarEvents (UserId, CalendarConnectionId, Provider, ProviderEventId, Title, StartDateTime, EndDateTime) VALUES ('{TodayFactory.SiblingOwnerId}', 1, 'google', 'e2', 'Next week', '{Iso(now.AddDays(7))}', '{Iso(now.AddDays(7).AddHours(1))}')",
            "CREATE TABLE MeetingFollowUps (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, WorkspaceId INTEGER, Title TEXT NOT NULL, Details TEXT, Owner TEXT, DueDate TEXT, Status TEXT NOT NULL DEFAULT 'pending', FollowUpType TEXT NOT NULL DEFAULT 'action', CreatedAt TEXT, UpdatedAt TEXT)",
            $"INSERT INTO MeetingFollowUps (UserId, Title, Owner, DueDate, Status) VALUES ('{TodayFactory.SiblingOwnerId}', 'Send the deck', 'Sam', '{D(-1)}', 'pending')",
            $"INSERT INTO MeetingFollowUps (UserId, Title, Status) VALUES ('{TodayFactory.SiblingOwnerId}', 'Already done', 'done')");

        // People: its own AtriumUpcoming (catch-ups and birthdays).
        Exec(Db(root, "people"), Users(),
            "CREATE TABLE AtriumUpcoming (Id INTEGER PRIMARY KEY, Source TEXT, ItemId TEXT, Title TEXT, Detail TEXT NULL, Date TEXT, Route TEXT, UpdatedAt TEXT)",
            $"INSERT INTO AtriumUpcoming (Source, ItemId, Title, Detail, Date, Route, UpdatedAt) VALUES ('people', '1:birthday', 'Ana''s birthday', 'turns 40', '{D(2)}', '/?id=1', '')",
            $"INSERT INTO AtriumUpcoming (Source, ItemId, Title, Detail, Date, Route, UpdatedAt) VALUES ('people', '2:reconnect', 'Catch up with Ben', 'last in touch {D(-40)}', '{D(-10)}', '/?id=2', '')",
            $"INSERT INTO AtriumUpcoming (Source, ItemId, Title, Detail, Date, Route, UpdatedAt) VALUES ('people', '3:reconnect', 'Catch up with Cy', null, '{D(5)}', '/?id=3', '')",
            $"INSERT INTO AtriumUpcoming (Source, ItemId, Title, Detail, Date, Route, UpdatedAt) VALUES ('people', '4:birthday', 'Old birthday', null, '{D(-1)}', '/?id=4', '')");

        // A newer app this version doesn't know: its AtriumUpcoming still shows, a bad route is dropped.
        Exec(Db(root, "some-new-app"),
            "CREATE TABLE AtriumUpcoming (Id INTEGER PRIMARY KEY, Source TEXT, ItemId TEXT, Title TEXT, Detail TEXT NULL, Date TEXT, Route TEXT, UpdatedAt TEXT)",
            $"INSERT INTO AtriumUpcoming (Source, ItemId, Title, Detail, Date, Route, UpdatedAt) VALUES ('pets', '7', 'Rex: vaccination', 'vet', '{D(6)}', 'javascript:alert(1)', '')");

        // Agent Hub: a job log (ModuleJobs) — the apps' notifications.
        var recent = DateTime.UtcNow.AddMinutes(-30).ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture);
        var old = DateTime.UtcNow.AddDays(-5).ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture);
        Exec(Db(root, "agent-hub"), Users(),
            "CREATE TABLE ModuleJobs (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, Module TEXT NOT NULL, JobType TEXT NOT NULL, Title TEXT NOT NULL, Status TEXT NOT NULL, ResultText TEXT, ErrorMessage TEXT, IsRead INTEGER NOT NULL, CreatedAt TEXT NOT NULL, CompletedAt TEXT, DurationMs INTEGER NOT NULL)",
            $"INSERT INTO ModuleJobs (UserId, Module, JobType, Title, Status, IsRead, CreatedAt, CompletedAt, DurationMs) VALUES ('{TodayFactory.SiblingOwnerId}', 'agents', 'run', 'Research run finished', 'completed', 0, '{recent}', '{recent}', 10)",
            $"INSERT INTO ModuleJobs (UserId, Module, JobType, Title, Status, IsRead, CreatedAt, DurationMs) VALUES ('{TodayFactory.SiblingOwnerId}', 'agents', 'run', 'Old run', 'completed', 0, '{old}', 10)",
            $"INSERT INTO ModuleJobs (UserId, Module, JobType, Title, Status, IsRead, CreatedAt, DurationMs) VALUES ('{TodayFactory.SiblingOwnerId}', 'agents', 'run', 'Still running', 'running', 0, '{recent}', 10)");
    }
}
