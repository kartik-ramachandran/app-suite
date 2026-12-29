using System.Text.Json;

namespace Subscriptions.Api.Services;

/// <summary>Reads the JSON object a model was asked for, tolerating code fences and chatter around it.</summary>
public static class LlmJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static T? Parse<T>(string? text) where T : class
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try { return JsonSerializer.Deserialize<T>(text[start..(end + 1)], Options); }
        catch (JsonException) { return null; }
    }
}
