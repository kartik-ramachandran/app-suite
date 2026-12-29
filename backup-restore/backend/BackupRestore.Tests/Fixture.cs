using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace BackupRestore.Tests;

/// <summary>
/// A temporary Atrium data root with two fixture apps beside this app's own folder:
///   root/notes-app/app.db (Notes table) + uploads/photo.bin
///   root/money-app/app.db (Bills table) + receipts/r1.txt
///   root/backup-restore/ (APP_DATA_DIR)
/// </summary>
public sealed class TempRoot : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "br-tests-" + Guid.NewGuid().ToString("N"));
    public string Own => Path.Combine(Root, "backup-restore");
    public string App(string slug) => Path.Combine(Root, slug);

    public TempRoot()
    {
        Directory.CreateDirectory(Own);
        MakeApp("notes-app", "Notes", new[] { "first note", "second note" });
        Directory.CreateDirectory(Path.Combine(App("notes-app"), "uploads"));
        File.WriteAllBytes(Path.Combine(App("notes-app"), "uploads", "photo.bin"), Enumerable.Range(0, 5000).Select(i => (byte)(i % 251)).ToArray());
        MakeApp("money-app", "Bills", new[] { "rent", "power" });
        Directory.CreateDirectory(Path.Combine(App("money-app"), "receipts"));
        File.WriteAllText(Path.Combine(App("money-app"), "receipts", "r1.txt"), "receipt one");
        Directory.CreateDirectory(Path.Combine(App("money-app"), "tmp"));
        File.WriteAllText(Path.Combine(App("money-app"), "tmp", "scratch.txt"), "never backed up");
    }

    public void MakeApp(string slug, string table, IEnumerable<string> rows)
    {
        Directory.CreateDirectory(App(slug));
        using var c = Open(Path.Combine(App(slug), "app.db"));
        Exec(c, $"PRAGMA journal_mode=WAL; CREATE TABLE IF NOT EXISTS {table} (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)");
        foreach (var r in rows) Exec(c, $"INSERT INTO {table} (Text) VALUES ('{r}')");
    }

    public static SqliteConnection Open(string file)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        c.Open();
        return c;
    }

    public static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public List<string> Rows(string slug, string table)
    {
        using var c = Open(Path.Combine(App(slug), "app.db"));
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT Text FROM {table} ORDER BY Id";
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        for (var i = 0; i < 5; i++)
        {
            try { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); return; }
            catch (IOException) { Thread.Sleep(200); }
            catch (UnauthorizedAccessException) { Thread.Sleep(200); }
        }
    }
}

public sealed class AppFactory : WebApplicationFactory<Program>
{
    public TempRoot Data { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("APP_DATA_DIR", Data.Own);
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={Path.Combine(Data.Own, "app.db")}");
        builder.UseSetting("Jwt:Key", "test-key-test-key-test-key-test-key-0123456789");
        builder.UseSetting("LocalMode:Enabled", "false");
    }

    /// <summary>A client signed in as a freshly registered user.</summary>
    public async Task<HttpClient> SignedInAsync()
    {
        var client = CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/register", new { email = $"u{Guid.NewGuid():N}@example.com", password = "a-good-password-1", name = "Tester" });
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", doc.RootElement.GetProperty("token").GetString());
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) Data.Dispose();
    }
}
