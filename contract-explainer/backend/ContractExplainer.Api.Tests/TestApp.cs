using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ContractExplainer.Api.Services;

namespace ContractExplainer.Api.Tests;

/// <summary>
/// The test data root: a temp folder standing in for Atrium's data folder. This
/// app's own folder is APP_DATA_DIR (process-wide, so set once for the whole run),
/// and fixture databases for the other apps go in sibling folders beside it.
/// </summary>
public static class TestRoot
{
    public static readonly string Root = Directory.CreateTempSubdirectory("atrium-contract-explainer-tests-").FullName;
    public static readonly string Own = Path.Combine(Root, "contract-explainer");

    static TestRoot()
    {
        Directory.CreateDirectory(Own);
        Environment.SetEnvironmentVariable("APP_DATA_DIR", Own);
    }

    /// <summary>Creates (or replaces) a sibling app's database from <paramref name="sql"/>.</summary>
    public static string SiblingDb(string slug, params string[] sql)
    {
        var dir = Directory.CreateDirectory(Path.Combine(Root, slug)).FullName;
        var path = Path.Combine(dir, "app.db");
        SqliteConnection.ClearAllPools();
        if (File.Exists(path)) File.Delete(path);
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        foreach (var s in sql)
        {
            using var c = conn.CreateCommand();
            c.CommandText = s;
            c.ExecuteNonQuery();
        }
        return path;
    }
}

/// <summary>A scripted model: answers from <see cref="Answer"/>; null means the provider is down.</summary>
public sealed class ScriptedAi : AiClient
{
    public Func<string?> Answer { get; set; } = () => null;
    public bool Available { get; set; } = true;
    public List<string> Prompts { get; } = [];

    public ScriptedAi() : base(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(), NullLogger<AiClient>.Instance) { }

    public override bool IsAvailable => Available;

    public override Task<string> CompleteAsync(string system, string user, int maxTokens, CancellationToken ct)
    {
        Prompts.Add(user);
        if (!Available) throw new UserFacingException(NotSetUp);
        return Task.FromResult(Answer() ?? throw new UserFacingException("The AI provider (Test) didn't answer. Try again in a moment."));
    }

    public override Task<string> VisionAsync(byte[] image, string mime, string system, string user, int maxTokens, CancellationToken ct) =>
        CompleteAsync(system, user, maxTokens, ct);
}

/// <summary>The app on a temp SQLite file inside the test data root, no AI keys, upcoming sharing on.</summary>
public class AppFactory : WebApplicationFactory<Program>
{
    public string DbPath { get; } = Path.Combine(TestRoot.Own, $"app-{Guid.NewGuid():N}.db");
    public ScriptedAi Ai { get; } = new();
    public Dictionary<string, string?> Settings { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = $"Data Source={DbPath}",
            ["Jwt:Key"] = "test-signing-key-test-signing-key-0123456789",
            ["Atrium:ShareUpcoming"] = "true",
            ["Anthropic:ApiKey"] = "", ["AzureOpenAI:ApiKey"] = "", ["AzureOpenAI:Endpoint"] = "", ["OpenAI:ApiKey"] = "", ["Ollama:Enabled"] = "false",
            ["LocalMode:Enabled"] = "false",
        };
        foreach (var (k, v) in Settings) settings[k] = v;
        foreach (var (k, v) in settings) builder.UseSetting(k, v);
        builder.ConfigureTestServices(s => s.AddScoped<AiClient>(_ => Ai));
    }

    /// <summary>A new account and a client signed in as it.</summary>
    public async Task<(HttpClient Client, string UserId)> SignedInAsync()
    {
        using var scope = Services.CreateScope();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var login = await auth.RegisterAsync($"user-{Guid.NewGuid():N}@example.com", "a-long-test-password-1", "Test User");
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        return (client, login.User.Id);
    }

    /// <summary>Rows of a query on this app's own database (read straight from the file).</summary>
    public List<Dictionary<string, object?>> Query(string sql)
    {
        using var conn = new SqliteConnection($"Data Source={DbPath};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var c = conn.CreateCommand();
        c.CommandText = sql;
        using var r = c.ExecuteReader();
        var rows = new List<Dictionary<string, object?>>();
        while (r.Read())
        {
            var row = new Dictionary<string, object?>();
            for (var i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        try { File.Delete(DbPath); } catch { /* still open on a slow machine */ }
    }
}

public static class Http
{
    public static async Task<JsonElement> JsonAsync(HttpResponseMessage r, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"expected {(int)expected}, got {(int)r.StatusCode}: {body}");
        if (string.IsNullOrWhiteSpace(body)) return default;
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    public static string Day(int offset) => DateTime.UtcNow.Date.AddDays(offset).ToString("yyyy-MM-dd");
}
