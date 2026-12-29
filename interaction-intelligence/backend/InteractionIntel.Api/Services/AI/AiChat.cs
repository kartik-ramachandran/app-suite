using System.Runtime.CompilerServices;
using System.Text;
using InteractionIntel.Api.Models;

namespace InteractionIntel.Api.Services;

/// <summary>One piece of a chat message: text, or an image (raw bytes + media type).</summary>
public sealed record AiPart(string? Text, byte[]? Data = null, string? MediaType = null)
{
    public static AiPart FromText(string text) => new(text);
    public static AiPart Image(byte[] data, string mediaType) => new(null, data, mediaType);
    public bool IsImage => Data is { Length: > 0 };
}

/// <summary>A provider-neutral chat message (system / user / assistant).</summary>
public sealed record AiMessage(string Role, IReadOnlyList<AiPart> Parts)
{
    public static AiMessage System(string text) => new("system", new[] { AiPart.FromText(text) });
    public static AiMessage User(string text) => new("user", new[] { AiPart.FromText(text) });
    public static AiMessage User(IEnumerable<AiPart> parts) => new("user", parts.ToList());
    public static AiMessage Assistant(string text) => new("assistant", new[] { AiPart.FromText(text) });

    public bool HasImages => Parts.Any(p => p.IsImage);
    public string Text => string.Join("\n\n", Parts.Where(p => p.Text != null).Select(p => p.Text));
}

/// <param name="MaxOutputTokens">Upper bound on the reply; null = provider default.</param>
/// <param name="Model">Model / deployment override; ignored by a provider that doesn't list it.</param>
public sealed record AiChatOptions(int? MaxOutputTokens = null, string? Model = null);

public sealed record AiChatResult(string Text, string Provider, string Model, int TokensUsed);

/// <summary>
/// Multi-turn, optionally multimodal chat. Every provider implements it; the
/// failover manager picks the first available one that can handle the request
/// (one with <see cref="SupportsVision"/> when any message carries an image).
/// </summary>
public interface IAiChat
{
    /// <summary>True when this provider can read images in <see cref="AiMessage.Parts"/>.</summary>
    bool SupportsVision => false;

    /// <summary>Default: text-only, via <see cref="IAIService.TestPromptAsync"/>.</summary>
    async Task<AiChatResult> CompleteChatAsync(IReadOnlyList<AiMessage> messages, AiChatOptions? options = null, CancellationToken ct = default)
    {
        if (this is not IAIService self) throw new NotSupportedException("Chat is not supported by this provider.");
        AiChatText.RejectImages(messages, self.ProviderName);
        var (system, user) = AiChatText.Flatten(messages);
        var response = await self.TestPromptAsync(new PromptTestRequest { PromptContent = system, UserInput = user }, ct);
        return new AiChatResult(response.Result, self.ProviderName, response.Model ?? string.Empty, response.TokensUsed);
    }

    /// <summary>Default: text-only, via <see cref="IAIService.StreamExecuteAsync"/>.</summary>
    async IAsyncEnumerable<string> StreamChatAsync(IReadOnlyList<AiMessage> messages, AiChatOptions? options = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (this is not IAIService self) throw new NotSupportedException("Chat is not supported by this provider.");
        AiChatText.RejectImages(messages, self.ProviderName);
        var system = string.Join("\n\n", messages.Where(m => m.Role == "system").Select(m => m.Text));
        var turns = messages.Where(m => m.Role != "system").Select(m => new ConversationMessage(m.Role, m.Text)).ToList();
        await foreach (var token in self.StreamExecuteAsync(system, turns, options?.Model, ct))
            yield return token;
    }
}

internal static class AiChatText
{
    public static void RejectImages(IReadOnlyList<AiMessage> messages, string provider)
    {
        if (messages.Any(m => m.HasImages))
            throw new NotSupportedException($"{provider} cannot read images.");
    }

    /// <summary>System messages joined into one prompt; the conversation rendered as one user turn.</summary>
    public static (string System, string User) Flatten(IReadOnlyList<AiMessage> messages)
    {
        var system = string.Join("\n\n", messages.Where(m => m.Role == "system").Select(m => m.Text));
        var turns = messages.Where(m => m.Role != "system").ToList();
        if (turns.Count == 1) return (system, turns[0].Text);

        var sb = new StringBuilder();
        foreach (var m in turns)
            sb.Append(m.Role == "assistant" ? "Assistant: " : "User: ").AppendLine(m.Text).AppendLine();
        return (system, sb.ToString().TrimEnd());
    }

    /// <summary>Split a data URI (or bare base64) into bytes and a media type.</summary>
    public static bool TryDecodeDataUri(string? dataUri, out byte[] bytes, out string mediaType)
    {
        bytes = Array.Empty<byte>();
        mediaType = "image/jpeg";
        if (string.IsNullOrWhiteSpace(dataUri)) return false;

        var comma = dataUri.IndexOf(',');
        if (dataUri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 5)
        {
            var header = dataUri[5..comma];
            var semi = header.IndexOf(';');
            if (semi > 0) mediaType = header[..semi];
        }
        try
        {
            bytes = Convert.FromBase64String(comma >= 0 ? dataUri[(comma + 1)..] : dataUri);
            return bytes.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
