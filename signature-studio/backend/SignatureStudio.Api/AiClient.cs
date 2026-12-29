using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SignatureStudio.Api;

/// <summary>No AI service could answer. The message is written for the person and safe to show.</summary>
public sealed class AiUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// One text-in, text-out call to whichever AI service is set up, in the same
/// configuration every app in the suite uses (Atrium hands these over as
/// environment variables):
///   AI:PreferredProvider            Claude | OpenAI | Azure | Ollama
///   Anthropic:ApiKey/Model/BaseUrl  Claude (BaseUrl also points at Atrium's
///                                   "Claude on this computer" bridge)
///   OpenAI:ApiKey/DefaultModel
///   AzureOpenAI:Endpoint/ApiKey/DeploymentName
///   Ollama:Enabled/BaseUrl/Model    a free model on this computer
/// The preferred service goes first; if it isn't set up or fails, the others
/// that are set up are tried in turn.
/// </summary>
public sealed class AiClient(IConfiguration config, ILogger<AiClient> log)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    /// <summary>A picture sent along with the question (e.g. a design to copy).</summary>
    public record Picture(string MediaType, string Base64)
    {
        public string DataUrl => $"data:{MediaType};base64,{Base64}";

        /// <summary>From a data: URL; null if it isn't a PNG, JPEG, GIF or WebP picture.</summary>
        public static Picture? FromDataUrl(string? dataUrl)
        {
            if (string.IsNullOrWhiteSpace(dataUrl)) return null;
            var m = System.Text.RegularExpressions.Regex.Match(dataUrl, @"^data:(image/(png|jpeg|gif|webp));base64,([A-Za-z0-9+/=]+)$");
            return m.Success ? new Picture(m.Groups[1].Value, m.Groups[3].Value) : null;
        }
    }

    private record Provider(string Name, Func<string, string, Picture?, CancellationToken, Task<string>> Call);

    public bool IsConfigured => Providers().Any();

    public async Task<string> CompleteAsync(string system, string user, CancellationToken ct, Picture? picture = null)
    {
        var providers = Providers().ToList();
        if (providers.Count == 0)
            throw new AiUnavailableException("No AI service is set up. Choose one in Atrium → Settings.");
        Exception? last = null;
        foreach (var p in providers)
        {
            try { return await p.Call(system, user, picture, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                log.LogWarning(ex, "AI provider {Provider} failed; trying the next one", p.Name);
            }
        }
        // The reason is in the log: a provider's own error text can carry keys, addresses and account details.
        throw new AiUnavailableException("The AI service didn't answer. Check its key and model in Settings, then try again.", last);
    }

    private IEnumerable<Provider> Providers()
    {
        var all = new List<Provider>();
        if (!string.IsNullOrWhiteSpace(config["Anthropic:ApiKey"])) all.Add(new("Claude", Claude));
        if (!string.IsNullOrWhiteSpace(config["AzureOpenAI:Endpoint"]) && !string.IsNullOrWhiteSpace(config["AzureOpenAI:ApiKey"])) all.Add(new("Azure", Azure));
        if (!string.IsNullOrWhiteSpace(config["OpenAI:ApiKey"])) all.Add(new("OpenAI", OpenAi));
        if (string.Equals(config["Ollama:Enabled"], "true", StringComparison.OrdinalIgnoreCase)) all.Add(new("Ollama", Ollama));
        var preferred = config["AI:PreferredProvider"] ?? "Claude";
        return all.OrderBy(p => string.Equals(p.Name, preferred, StringComparison.OrdinalIgnoreCase) ? 0 : 1);
    }

    private async Task<string> Claude(string system, string user, Picture? picture, CancellationToken ct)
    {
        var baseUrl = (config["Anthropic:BaseUrl"] is { Length: > 0 } b ? b : "https://api.anthropic.com").TrimEnd('/');
        var model = config["Anthropic:Model"] is { Length: > 0 } m ? m : "claude-sonnet-5-5";
        var body = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = 16000,
            ["system"] = system,
            ["messages"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["content"] = picture is null
                    ? user
                    : new JsonArray(
                        new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = picture.MediaType, ["data"] = picture.Base64 } },
                        new JsonObject { ["type"] = "text", ["text"] = user }),
            }),
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/v1/messages") { Content = Json(body) };
        req.Headers.Add("x-api-key", config["Anthropic:ApiKey"]);
        req.Headers.Add("anthropic-version", "2023-06-01");
        var json = await Send(req, ct);
        return string.Concat((json["content"]?.AsArray() ?? []).Select(b => b?["text"]?.GetValue<string>() ?? ""));
    }

    private async Task<string> OpenAi(string system, string user, Picture? picture, CancellationToken ct)
    {
        var model = config["OpenAI:DefaultModel"] is { Length: > 0 } m ? m : "gpt-4o";
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions") { Content = Json(ChatBody(model, system, user, picture)) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config["OpenAI:ApiKey"]);
        return ChatText(await Send(req, ct));
    }

    private async Task<string> Azure(string system, string user, Picture? picture, CancellationToken ct)
    {
        var endpoint = config["AzureOpenAI:Endpoint"]!.TrimEnd('/');
        var deployment = config["AzureOpenAI:DeploymentName"] is { Length: > 0 } d ? d : "gpt-4o";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{endpoint}/openai/deployments/{deployment}/chat/completions?api-version=2024-10-21") { Content = Json(ChatBody(null, system, user, picture)) };
        req.Headers.Add("api-key", config["AzureOpenAI:ApiKey"]);
        return ChatText(await Send(req, ct));
    }

    private async Task<string> Ollama(string system, string user, Picture? picture, CancellationToken ct)
    {
        var baseUrl = (config["Ollama:BaseUrl"] is { Length: > 0 } b ? b : "http://localhost:11434").TrimEnd('/');
        var body = new JsonObject
        {
            ["model"] = config["Ollama:Model"] is { Length: > 0 } m ? m : "llama3.2",
            ["stream"] = false,
            ["format"] = "json",
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system },
                picture is null
                    ? new JsonObject { ["role"] = "user", ["content"] = user }
                    // Needs a vision model (e.g. llama3.2-vision) to see it.
                    : new JsonObject { ["role"] = "user", ["content"] = user, ["images"] = new JsonArray(picture.Base64) }),
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/chat") { Content = Json(body) };
        var json = await Send(req, ct);
        return json["message"]?["content"]?.GetValue<string>() ?? "";
    }

    // Newer OpenAI models reject max_tokens and non-default temperature, so neither is sent.
    private static JsonObject ChatBody(string? model, string system, string user, Picture? picture)
    {
        JsonNode content = picture is null
            ? JsonValue.Create(user)!
            : new JsonArray(
                new JsonObject { ["type"] = "text", ["text"] = user },
                new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = picture.DataUrl } });
        var body = new JsonObject
        {
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = content }),
            ["response_format"] = new JsonObject { ["type"] = "json_object" },
        };
        if (model is not null) body["model"] = model;
        return body;
    }

    private static string ChatText(JsonNode json) => json["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? "";

    private static StringContent Json(JsonNode body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

    private static async Task<JsonNode> Send(HttpRequestMessage req, CancellationToken ct)
    {
        using var res = await Http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            string message = text;
            try { message = JsonNode.Parse(text)?["error"]?["message"]?.GetValue<string>() ?? text; } catch (JsonException) { }
            throw new HttpRequestException($"{(int)res.StatusCode}: {message[..Math.Min(message.Length, 300)]}");
        }
        return JsonNode.Parse(text) ?? throw new HttpRequestException("Empty answer");
    }
}
