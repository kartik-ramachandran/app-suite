using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace HomeInventory.Api.Tests;

/// <summary>
/// The app on a temp SQLite file, with APP_DATA_DIR set to a temp folder laid out
/// like Atrium's: &lt;root&gt;/home-inventory/ is this app's, and sibling app folders
/// (fixture databases) sit next to it. No AI provider is configured.
/// </summary>
public sealed class AppFactory : WebApplicationFactory<Program>
{
    public string Root { get; } = Directory.CreateTempSubdirectory("atrium-test-").FullName;
    public string DataDir => Path.Combine(Root, "home-inventory");
    public string SiblingDir(string slug) => Directory.CreateDirectory(Path.Combine(Root, slug)).FullName;

    public AppFactory()
    {
        Directory.CreateDirectory(DataDir);
        Environment.SetEnvironmentVariable("APP_DATA_DIR", DataDir);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={Path.Combine(DataDir, "app.db")};Pooling=False");
        builder.UseSetting("Jwt:Key", "test-signing-key-that-is-long-enough-for-hmac-sha256-0123456789");
        builder.UseSetting("LocalMode:Enabled", "false");
        foreach (var k in new[] { "Anthropic:ApiKey", "AzureOpenAI:Endpoint", "AzureOpenAI:ApiKey", "OpenAI:ApiKey" }) builder.UseSetting(k, "");
        builder.UseSetting("Ollama:Enabled", "false");
    }

    /// <summary>A client signed in as a new account.</summary>
    public async Task<HttpClient> SignedInAsync(string? email = null)
    {
        var client = CreateClient();
        email ??= $"u{Guid.NewGuid():N}@example.test";
        var res = await client.PostAsJsonAsync("/api/auth/register", new { email, password = $"{Guid.NewGuid():N}Aa1!", name = "Test Person" });
        res.EnsureSuccessStatusCode();
        var token = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

[CollectionDefinition("app")]
public sealed class AppCollection : ICollectionFixture<AppFactory>;

public static class Json
{
    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage res)
    {
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>A tiny valid PNG as a data: URI.</summary>
    public const string Png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==";
}
