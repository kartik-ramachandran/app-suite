using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using LocalModels.Api.Services;

namespace LocalModels.Api.Ollama;

public sealed record InstalledModel(string Name, long SizeBytes, string? Family, string? ParameterSize, string? Quantization, DateTime? ModifiedAt);

public sealed record TryResult(string Reply, string Model, long EvalCount, double TokensPerSecond, long DurationMs);

/// <summary>
/// Model management calls to Ollama (/api/version, /api/tags, /api/pull,
/// /api/delete, /api/chat), ported from GenPrompt's Modules/LocalModels.
/// Every call goes to <see cref="OllamaSettings.BaseUri"/> (loopback only) through
/// the "ollama" HttpClient, which has no proxy and follows no redirects.
/// </summary>
public sealed class OllamaAdminClient
{
    public const string HttpClientName = "ollama";

    private static readonly JsonSerializerOptions Compact = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly HttpClient _http;
    private readonly OllamaSettings _settings;

    public OllamaAdminClient(IHttpClientFactory http, OllamaSettings settings)
    {
        _http = http.CreateClient(HttpClientName);
        _settings = settings;
    }

    private Uri Url(string path)
    {
        if (_settings.BaseUri is not { } baseUri) throw new UserFacingException(_settings.Problem ?? "The Ollama address can't be used.");
        return new Uri(baseUri, path);
    }

    public async Task<string?> VersionAsync(CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(4));
        var r = await _http.GetFromJsonAsync<VersionResponse>(Url("api/version"), cts.Token);
        return r?.Version;
    }

    public async Task<List<InstalledModel>> InstalledAsync(CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var r = await _http.GetFromJsonAsync<TagsResponse>(Url("api/tags"), cts.Token);
        return (r?.Models ?? new()).Select(m => new InstalledModel(m.Name, m.Size, m.Details?.Family, m.Details?.ParameterSize,
            m.Details?.QuantizationLevel, m.ModifiedAt)).OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>Ollama's pull progress, one JSON object per line, each re-serialised from known fields only.</summary>
    public async IAsyncEnumerable<string> PullAsync(string name, [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Url("api/pull"))
        {
            Content = JsonContent.Create(new { model = name, stream = true }),
        };
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            yield return JsonSerializer.Serialize(new PullLine { Error = await ErrorAsync(response, ct) }, Compact);
            yield break;
        }
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            PullLine? parsed;
            try { parsed = JsonSerializer.Deserialize<PullLine>(line); }
            catch (JsonException) { continue; }
            if (parsed == null) continue;
            if (parsed.Error is { } e) parsed.Error = Trim(e);
            if (parsed.Status is { } s) parsed.Status = Trim(s);
            yield return JsonSerializer.Serialize(parsed, Compact);
        }
    }

    public async Task<bool> DeleteAsync(string name, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, Url("api/delete")) { Content = JsonContent.Create(new { model = name }) };
        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return false;
        if (!response.IsSuccessStatusCode) throw new UserFacingException("Ollama refused to delete the model: " + await ErrorAsync(response, ct));
        return true;
    }

    public async Task<TryResult> TryAsync(string model, string prompt, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(5)); // a first run loads the model, which can take a while
        using var response = await _http.PostAsJsonAsync(Url("api/chat"), new
        {
            model,
            stream = false,
            messages = new[] { new { role = "user", content = prompt } },
            options = new { num_predict = 256 },
        }, cts.Token);
        if (!response.IsSuccessStatusCode) throw new UserFacingException("Ollama could not run the model: " + await ErrorAsync(response, cts.Token));
        var r = await response.Content.ReadFromJsonAsync<ChatResponse>(cts.Token) ?? throw new UserFacingException("Ollama sent an empty reply.");
        return new TryResult(r.Message?.Content?.Trim() ?? "", r.Model ?? model, r.EvalCount ?? 0,
            TokensPerSecond(r.EvalCount ?? 0, r.EvalDuration ?? 0), (long)((r.TotalDuration ?? 0) / 1e6));
    }

    /// <summary>Generated tokens per second of generation time (Ollama reports durations in nanoseconds).</summary>
    public static double TokensPerSecond(long evalCount, long evalDurationNs)
    {
        var seconds = evalDurationNs / 1e9;
        return seconds > 0 ? Math.Round(evalCount / seconds, 1) : 0;
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var e) && e.GetString() is { } msg) return Trim(msg);
        }
        catch (JsonException) { }
        return $"HTTP {(int)response.StatusCode}";
    }

    private static string Trim(string s) => s.Length > 200 ? s[..200] : s;

    public sealed class PullLine
    {
        [JsonPropertyName("status")] public string? Status { get; set; }
        [JsonPropertyName("digest")] public string? Digest { get; set; }
        [JsonPropertyName("total")] public long? Total { get; set; }
        [JsonPropertyName("completed")] public long? Completed { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
    }

    private sealed class VersionResponse { [JsonPropertyName("version")] public string? Version { get; set; } }
    private sealed class TagsResponse { [JsonPropertyName("models")] public List<Tag> Models { get; set; } = new(); }
    private sealed class Tag
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("size")] public long Size { get; set; }
        [JsonPropertyName("modified_at")] public DateTime? ModifiedAt { get; set; }
        [JsonPropertyName("details")] public TagDetails? Details { get; set; }
    }
    private sealed class TagDetails
    {
        [JsonPropertyName("family")] public string? Family { get; set; }
        [JsonPropertyName("parameter_size")] public string? ParameterSize { get; set; }
        [JsonPropertyName("quantization_level")] public string? QuantizationLevel { get; set; }
    }
    private sealed class ChatMessage { [JsonPropertyName("content")] public string? Content { get; set; } }
    private sealed class ChatResponse
    {
        [JsonPropertyName("model")] public string? Model { get; set; }
        [JsonPropertyName("message")] public ChatMessage? Message { get; set; }
        [JsonPropertyName("eval_count")] public long? EvalCount { get; set; }
        [JsonPropertyName("eval_duration")] public long? EvalDuration { get; set; }
        [JsonPropertyName("total_duration")] public long? TotalDuration { get; set; }
    }
}
