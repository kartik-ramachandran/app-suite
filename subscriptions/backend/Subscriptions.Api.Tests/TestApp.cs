using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Subscriptions.Api.Tests;

/// <summary>
/// The app on a temp SQLite file, with a temp APP_DATA_DIR inside a temp
/// Atrium data root, so tests can put fixture databases of other apps in the
/// sibling folders. No AI provider is configured.
/// </summary>
public class TestApp : WebApplicationFactory<Program>
{
    public const string Slug = "subscriptions";
    public string DataRoot { get; } = Path.Combine(Path.GetTempPath(), "atrium-tests", Guid.NewGuid().ToString("N"));
    public string DataDir => Path.Combine(DataRoot, Slug);
    public string DbPath => Path.Combine(DataDir, "app.db");

    public TestApp() => Directory.CreateDirectory(DataDir);

    /// <summary>Run as Atrium does: local mode on (requests look like they come from this computer, to the app's own port).</summary>
    protected virtual bool Local => false;
    public const int FrontendPort = 5310;

    /// <summary>A sibling app's data folder (created), for fixture databases.</summary>
    public string SiblingDb(string slug)
    {
        var dir = Path.Combine(DataRoot, slug);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "app.db");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("APP_DATA_DIR", DataDir);
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={DbPath}");
        builder.UseSetting("Jwt:Key", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48)));
        builder.UseSetting("LocalMode:Enabled", Local ? "true" : "false");
        if (Local) builder.ConfigureServices(s => s.AddSingleton<IStartupFilter, LoopbackFilter>());
        foreach (var key in new[] { "Anthropic:ApiKey", "AzureOpenAI:Endpoint", "AzureOpenAI:ApiKey", "OpenAI:ApiKey" })
            builder.UseSetting(key, "");
        builder.UseSetting("Ollama:Enabled", "false");
    }

    public sealed record SignedIn(HttpClient Client, string UserId, string Email);

    /// <summary>A client addressed to the app's own localhost port, as the local-mode guard requires.</summary>
    public HttpClient Client() => CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"http://localhost:{FrontendPort}") });

    /// <summary>The local-mode owner's session (local mode only).</summary>
    public async Task<SignedIn> OwnerAsync()
    {
        var client = Client();
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/local-session");
        req.Headers.Add("X-Local-Session", "1");
        var r = await client.SendAsync(req);
        r.EnsureSuccessStatusCode();
        var body = await r.Content.ReadFromJsonAsync<LoginBody>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body!.Token);
        return new SignedIn(client, body.User.Id, "owner@local.invalid");
    }

    /// <summary>A new account and a client carrying its token.</summary>
    public async Task<SignedIn> SignInAsync(string? email = null)
    {
        var client = Client();
        email ??= $"u{Guid.NewGuid():N}@example.com";
        var r = await client.PostAsJsonAsync("/api/auth/register", new { email, password = "Test-password-123!", name = "Tester" });
        r.EnsureSuccessStatusCode();
        var body = await r.Content.ReadFromJsonAsync<LoginBody>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body!.Token);
        return new SignedIn(client, body.User.Id, email);
    }

    private sealed class LoopbackFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, n) => { ctx.Connection.RemoteIpAddress = IPAddress.Loopback; return n(ctx); });
            next(app);
        };
    }

    private sealed record UserBody(string Id);
    private sealed record LoginBody(string Token, UserBody User);

    /// <summary>Run SQL against a database file (fixture set-up and assertions).</summary>
    public static void Exec(string dbPath, string sql, params (string, object?)[] args)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public static List<object?[]> Query(string dbPath, string sql, params (string, object?)[] args)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        var rows = new List<object?[]>();
        while (r.Read())
        {
            var row = new object?[r.FieldCount];
            for (var i = 0; i < r.FieldCount; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(DataRoot, true); } catch { /* a file still held open; the temp folder is cleaned later */ }
    }
}

/// <summary>The app as Atrium runs it: local mode, one owner.</summary>
public sealed class LocalTestApp : TestApp
{
    protected override bool Local => true;
}
