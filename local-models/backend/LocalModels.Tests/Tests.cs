using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using LocalModels.Api.Ollama;

namespace LocalModels.Tests;

/// <summary>A stand-in for Ollama's HTTP API: records every request and answers like Ollama does.</summary>
public sealed class FakeOllama : HttpMessageHandler
{
    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();
    public HashSet<string> Models { get; } = new() { "llama3.2:latest", "qwen2.5:7b" };
    public bool Down { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Enqueue(request);
        if (Down) throw new HttpRequestException("connection refused");
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
        string? Model() => body.Length == 0 ? null : JsonDocument.Parse(body).RootElement.GetProperty("model").GetString();
        switch (request.Method.Method, path)
        {
            case ("GET", "/api/version"):
                return Json(new { version = "0.9.0" });
            case ("GET", "/api/tags"):
                return Json(new { models = Models.Order().Select(m => new { name = m, size = 2_000_000_000L, modified_at = "2026-12-01T10:00:00Z", details = new { family = "llama", parameter_size = "3B", quantization_level = "Q4_K_M" } }) });
            case ("POST", "/api/pull"):
            {
                var name = Model()!;
                if (name == "missing-model") return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":\"pull model manifest: file does not exist\"}") };
                var lines = new StringBuilder();
                lines.AppendLine("{\"status\":\"pulling manifest\"}");
                lines.AppendLine("{\"status\":\"pulling abc\",\"digest\":\"sha256:abc\",\"total\":1000,\"completed\":250}");
                lines.AppendLine("{\"status\":\"pulling abc\",\"digest\":\"sha256:abc\",\"total\":1000,\"completed\":1000,\"secret\":\"dropped\"}");
                lines.AppendLine("not json");
                lines.AppendLine("{\"status\":\"success\"}");
                Models.Add(name.Contains(':') ? name : name + ":latest");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(lines.ToString()) };
            }
            case ("DELETE", "/api/delete"):
                return Models.Remove(Model()!) ? new HttpResponseMessage(HttpStatusCode.OK) : new HttpResponseMessage(HttpStatusCode.NotFound);
            case ("POST", "/api/chat"):
                return Json(new { model = Model(), message = new { role = "assistant", content = " Hello there! " }, eval_count = 50, eval_duration = 2_000_000_000L, total_duration = 2_500_000_000L });
            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private static HttpResponseMessage Json(object o) => new(HttpStatusCode.OK) { Content = JsonContent.Create(o) };
}

public sealed class AppFactory : WebApplicationFactory<Program>
{
    public FakeOllama Ollama { get; } = new();
    public string DataDir { get; } = Path.Combine(Path.GetTempPath(), "lm-tests-" + Guid.NewGuid().ToString("N"), "local-models");
    private readonly Dictionary<string, string?> _settings;

    public AppFactory(Dictionary<string, string?>? settings = null) => _settings = settings ?? new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("APP_DATA_DIR", DataDir);
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={Path.Combine(DataDir, "app.db")}");
        builder.UseSetting("Jwt:Key", "test-key-test-key-test-key-test-key-0123456789");
        builder.UseSetting("LocalMode:Enabled", "false");
        foreach (var (k, v) in _settings) builder.UseSetting(k, v);
        builder.ConfigureTestServices(s => s.AddHttpClient(OllamaAdminClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Ollama));
    }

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
        if (!disposing) return;
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Path.GetDirectoryName(DataDir)!, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public class LogicTests
{
    private static OllamaSettings From(params (string, string?)[] kv) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(kv.ToDictionary(x => x.Item1, x => x.Item2)).Build());

    [Fact]
    public void Uses_Atriums_Ollama_address_and_model()
    {
        var s = From(("Ollama:Enabled", "true"), ("Ollama:BaseUrl", "http://127.0.0.1:11500/v1/"), ("Ollama:Model", "qwen2.5:7b"));
        Assert.True(s.AppsUseOllama);
        Assert.Equal("http://127.0.0.1:11500", s.BaseUrl);
        Assert.Equal(new Uri("http://127.0.0.1:11500/"), s.BaseUri);
        Assert.Equal("qwen2.5:7b", s.AppsModel);
        Assert.Null(s.Problem);
    }

    [Fact]
    public void Defaults_to_localhost_11434_when_Atrium_passes_nothing()
    {
        var s = From();
        Assert.False(s.AppsUseOllama);
        Assert.Equal("http://localhost:11434", s.BaseUrl);
        Assert.Null(s.AppsModel);
    }

    [Theory]
    [InlineData("http://192.168.1.10:11434")]
    [InlineData("http://ollama.example.com")]
    [InlineData("http://user:pw@localhost:11434")]
    [InlineData("file:///etc/passwd")]
    [InlineData("http://localhost.evil.com:11434")]
    public void Never_calls_anything_but_this_computer(string url)
    {
        var s = From(("Ollama:BaseUrl", url));
        Assert.NotNull(s.Problem);
        Assert.Null(s.BaseUri);
    }

    [Theory]
    [InlineData("llama3.2", true)]
    [InlineData("qwen2.5:7b", true)]
    [InlineData("library/mistral:latest", true)]
    [InlineData("", false)]
    [InlineData("../../etc", false)]
    [InlineData("a b", false)]
    [InlineData("-rf", false)]
    public void Model_names_are_checked(string name, bool ok) => Assert.Equal(ok, OllamaSettings.ValidModel(name));

    [Fact]
    public void Tokens_per_second_uses_generation_time()
    {
        Assert.Equal(25.0, OllamaAdminClient.TokensPerSecond(50, 2_000_000_000));
        Assert.Equal(0, OllamaAdminClient.TokensPerSecond(50, 0));
    }
}

public class ApiTests
{
    private static async Task<JsonElement> Json(HttpResponseMessage res) =>
        JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task Every_endpoint_needs_a_session()
    {
        using var f = new AppFactory();
        var anon = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/models/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/models/installed")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/models/pull", new { name = "llama3.2" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.DeleteAsync("/api/models/installed?name=llama3.2")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PutAsJsonAsync("/api/models/default", new { model = "llama3.2" })).StatusCode);
        Assert.Empty(f.Ollama.Requests);
    }

    [Fact]
    public async Task Status_and_installed_models()
    {
        using var f = new AppFactory(new() { ["Ollama:Enabled"] = "true", ["Ollama:Model"] = "llama3.2" });
        var c = await f.SignedInAsync();
        var s = await Json(await c.GetAsync("/api/models/status"));
        Assert.True(s.GetProperty("reachable").GetBoolean());
        Assert.Equal("0.9.0", s.GetProperty("version").GetString());
        Assert.True(s.GetProperty("appsUseOllama").GetBoolean());
        Assert.Equal("llama3.2", s.GetProperty("appsModel").GetString());
        var list = await Json(await c.GetAsync("/api/models/installed"));
        Assert.Equal(new[] { "llama3.2:latest", "qwen2.5:7b" }, list.EnumerateArray().Select(m => m.GetProperty("name").GetString()));
        Assert.All(f.Ollama.Requests, r => Assert.Equal("localhost", r.RequestUri!.Host));
    }

    [Fact]
    public async Task Ollama_being_down_is_a_plain_message_not_an_exception()
    {
        using var f = new AppFactory();
        f.Ollama.Down = true;
        var c = await f.SignedInAsync();
        var s = await Json(await c.GetAsync("/api/models/status"));
        Assert.False(s.GetProperty("reachable").GetBoolean());
        Assert.StartsWith("Ollama didn't answer", s.GetProperty("error").GetString());
        var res = await c.GetAsync("/api/models/installed");
        Assert.Equal(HttpStatusCode.BadGateway, res.StatusCode);
        Assert.DoesNotContain("connection refused", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_remote_address_is_refused_without_calling_it()
    {
        using var f = new AppFactory(new() { ["Ollama:BaseUrl"] = "http://10.0.0.5:11434" });
        var c = await f.SignedInAsync();
        var s = await Json(await c.GetAsync("/api/models/status"));
        Assert.Contains("this computer", s.GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/models/installed")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/models/pull", new { name = "llama3.2" })).StatusCode);
        Assert.Empty(f.Ollama.Requests);
    }

    [Fact]
    public async Task Pull_relays_progress_as_events_with_known_fields_only()
    {
        using var f = new AppFactory();
        var c = await f.SignedInAsync();
        var res = await c.PostAsJsonAsync("/api/models/pull", new { name = "mistral" });
        Assert.Equal("text/event-stream", res.Content.Headers.ContentType?.MediaType);
        var text = await res.Content.ReadAsStringAsync();
        var data = text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Where(e => e.StartsWith("data: ")).Select(e => e[6..]).ToList();
        Assert.Equal(4, data.Count);
        Assert.Contains("\"completed\":250", data[1]);
        Assert.DoesNotContain("secret", text);
        Assert.Contains("\"status\":\"success\"", data[3]);
        Assert.Contains("event: done", text);
        Assert.Contains("mistral:latest", f.Ollama.Models);

        var bad = await c.PostAsJsonAsync("/api/models/pull", new { name = "x; rm -rf" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var missing = await (await c.PostAsJsonAsync("/api/models/pull", new { name = "missing-model" })).Content.ReadAsStringAsync();
        Assert.Contains("file does not exist", missing);
    }

    [Fact]
    public async Task Try_reports_tokens_per_second()
    {
        using var f = new AppFactory();
        var c = await f.SignedInAsync();
        var r = await Json(await c.PostAsJsonAsync("/api/models/try", new { model = "qwen2.5:7b", prompt = "Hi" }));
        Assert.Equal("Hello there!", r.GetProperty("reply").GetString());
        Assert.Equal(25.0, r.GetProperty("tokensPerSecond").GetDouble());
        Assert.Equal(50, r.GetProperty("evalCount").GetInt64());
        Assert.Equal(2500, r.GetProperty("durationMs").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/models/try", new { model = "qwen2.5:7b", prompt = new string('x', 2001) })).StatusCode);
    }

    [Fact]
    public async Task Use_for_all_apps_writes_the_file_Atrium_reads_and_delete_clears_it()
    {
        using var f = new AppFactory(new() { ["Ollama:Enabled"] = "true", ["Ollama:Model"] = "qwen2.5:7b" });
        var c = await f.SignedInAsync();
        var notInstalled = await c.PutAsJsonAsync("/api/models/default", new { model = "phi3" });
        Assert.Equal(HttpStatusCode.BadRequest, notInstalled.StatusCode);
        Assert.Contains("isn't installed", (await Json(notInstalled)).GetProperty("error").GetString());

        var s = await Json(await c.PutAsJsonAsync("/api/models/default", new { model = "llama3.2" }));
        Assert.Equal("llama3.2", s.GetProperty("chosenDefault").GetString());
        Assert.True(s.GetProperty("chosenPending").GetBoolean()); // Atrium still gives the apps qwen2.5:7b
        var file = Path.Combine(f.DataDir, "use-for-all-apps.json");
        using (var doc = JsonDocument.Parse(File.ReadAllText(file)))
        {
            Assert.Equal("llama3.2", doc.RootElement.GetProperty("model").GetString());
            Assert.Equal("http://localhost:11434", doc.RootElement.GetProperty("baseUrl").GetString());
        }

        // Deleting the chosen model clears the choice.
        Assert.Equal(HttpStatusCode.OK, (await c.DeleteAsync("/api/models/installed?name=llama3.2:latest")).StatusCode);
        Assert.False(File.Exists(file));
        Assert.Equal(HttpStatusCode.NotFound, (await c.DeleteAsync("/api/models/installed?name=llama3.2:latest")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.DeleteAsync("/api/models/installed?name=..%2F..")).StatusCode);
    }

    [Fact]
    public async Task Choice_matching_what_Atrium_passes_is_not_pending()
    {
        using var f = new AppFactory(new() { ["Ollama:Enabled"] = "true", ["Ollama:Model"] = "llama3.2" });
        var c = await f.SignedInAsync();
        var s = await Json(await c.PutAsJsonAsync("/api/models/default", new { model = "llama3.2:latest" }));
        Assert.False(s.GetProperty("chosenPending").GetBoolean());
        var cleared = await Json(await c.DeleteAsync("/api/models/default"));
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("chosenDefault").ValueKind);
    }
}
