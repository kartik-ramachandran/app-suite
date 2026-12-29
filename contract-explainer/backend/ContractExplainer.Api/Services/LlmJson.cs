using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace ContractExplainer.Api.Services;

/// <summary>
/// Getting JSON out of a model reply. Models wrap it in ```json fences, put a
/// sentence before or after it, or return it bare; this finds the JSON value
/// in all of those. (There used to be a dozen private copies of this, each
/// handling a slightly different subset of the cases.)
/// </summary>
public static class LlmJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>
    /// Strip a surrounding markdown code fence (```json … ``` or ``` … ```), if
    /// any, and trim. Text without a fence is returned trimmed.
    /// </summary>
    public static string StripFence(string? raw)
    {
        var text = (raw ?? string.Empty).Trim();
        if (!text.StartsWith("```", StringComparison.Ordinal)) return text;

        var firstNewline = text.IndexOf('\n');
        text = firstNewline >= 0 ? text[(firstNewline + 1)..] : text[3..];
        var close = text.LastIndexOf("```", StringComparison.Ordinal);
        if (close >= 0) text = text[..close];
        return text.Trim();
    }

    /// <summary>
    /// The JSON object or array in <paramref name="raw"/>: the fenced block if
    /// there is one, otherwise the span from the first '{' or '[' to its
    /// matching close (string-aware), otherwise the trimmed text. Never throws.
    /// </summary>
    public static string ExtractJsonBlock(string? raw)
    {
        var text = raw ?? string.Empty;

        // A fence anywhere in the reply (not only at the start).
        var fence = text.IndexOf("```", StringComparison.Ordinal);
        if (fence >= 0)
        {
            var bodyStart = text.IndexOf('\n', fence);
            if (bodyStart >= 0)
            {
                var close = text.IndexOf("```", bodyStart, StringComparison.Ordinal);
                var inner = close >= 0 ? text[(bodyStart + 1)..close] : text[(bodyStart + 1)..];
                var innerBlock = BalancedBlock(inner);
                if (innerBlock != null) return innerBlock;
            }
        }

        return BalancedBlock(text) ?? text.Trim();
    }

    /// <summary><see cref="ExtractJsonBlock"/>, or "{}" when the reply is empty.</summary>
    public static string ExtractJsonOrEmptyObject(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? "{}" : ExtractJsonBlock(raw);

    /// <summary><see cref="ExtractJsonBlock"/>, then checked: throws <see cref="JsonException"/> when the block is not valid JSON.</summary>
    public static string RequireJsonBlock(string? raw)
    {
        var block = ExtractJsonBlock(raw);
        using var _ = JsonDocument.Parse(block);
        return block;
    }

    /// <summary>Deserialize the JSON in a model reply. False (and default) when there is none or it doesn't fit <typeparamref name="T"/>.</summary>
    public static bool TryParse<T>(string? raw, [MaybeNullWhen(false)] out T value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        try
        {
            value = JsonSerializer.Deserialize<T>(ExtractJsonBlock(raw), Options);
            return value != null;
        }
        catch (JsonException)
        {
            value = default;
            return false;
        }
    }

    /// <summary>Like <see cref="TryParse{T}"/> but returns null on failure.</summary>
    public static T? ParseOrDefault<T>(string? raw) where T : class =>
        TryParse<T>(raw, out var value) ? value : null;

    /// <summary>The first balanced {...} or [...] span, ignoring brackets inside strings.</summary>
    private static string? BalancedBlock(string text)
    {
        var start = text.IndexOfAny(new[] { '{', '[' });
        if (start < 0) return null;

        var stack = new Stack<char>();
        var inString = false;
        var escaped = false;
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (inString)
            {
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') inString = false;
                continue;
            }
            switch (c)
            {
                case '"': inString = true; break;
                case '{': stack.Push('}'); break;
                case '[': stack.Push(']'); break;
                case '}':
                case ']':
                    if (stack.Count == 0 || stack.Pop() != c) return text[start..].Trim();
                    if (stack.Count == 0) return text[start..(i + 1)];
                    break;
            }
        }
        // Unbalanced (truncated reply): hand back what there is.
        return text[start..].Trim();
    }
}
