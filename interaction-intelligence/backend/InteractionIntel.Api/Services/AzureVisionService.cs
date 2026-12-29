namespace InteractionIntel.Api.Services;

/// <summary>
/// Vision + text helper for the snap-tools (Wardrobe, Kitchen, Bills, Study…).
///
/// Despite the historical name it is no longer Azure-only: it goes through the
/// platform's provider failover, so any configured provider that can read
/// images (Azure OpenAI, OpenAI, Bedrock/Claude, an Ollama vision model)
/// serves image requests, and any provider serves text. Images are analysed in
/// memory and never persisted here.
/// </summary>
public class AzureVisionService
{
    private readonly IAIService _ai;

    public AzureVisionService(IAIService ai) => _ai = ai;

    /// <summary>True when some configured provider can read images.</summary>
    public bool IsAvailable => _ai.SupportsVision;

    /// <summary>True when some configured provider can do text completion.</summary>
    public bool IsTextAvailable => _ai.IsAvailable;

    /// <summary>Run a vision prompt over a single image (data-URI or raw base64). Returns the model's text.</summary>
    public async Task<string> AnalyzeAsync(string base64Image, string systemPrompt, string userPrompt, int maxTokens = 600, CancellationToken ct = default)
    {
        if (!AiChatText.TryDecodeDataUri(base64Image, out var bytes, out var mime))
            throw new UserFacingException("That image could not be read — please try again.");

        var result = await _ai.CompleteChatAsync(new[]
        {
            AiMessage.System(systemPrompt),
            AiMessage.User(new[] { AiPart.FromText(userPrompt), AiPart.Image(bytes, mime) }),
        }, new AiChatOptions(MaxOutputTokens: maxTokens), ct);
        return result.Text;
    }

    /// <summary>Text-only completion.</summary>
    public async Task<string> CompleteTextAsync(string systemPrompt, string userPrompt, int maxTokens = 1600, CancellationToken ct = default)
    {
        var result = await _ai.CompleteChatAsync(new[] { AiMessage.System(systemPrompt), AiMessage.User(userPrompt) },
            new AiChatOptions(MaxOutputTokens: maxTokens), ct);
        return result.Text;
    }
}
