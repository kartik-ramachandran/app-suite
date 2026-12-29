using OpenAI.Chat;

namespace ContractExplainer.Api.Services;

/// <summary>
/// The app's one way to ask the AI: Claude, Azure OpenAI, OpenAI or a local
/// Ollama model, whichever Atrium passes (see <see cref="AiChatClients"/>).
/// A provider error becomes a <see cref="UserFacingException"/> with a plain
/// message; the provider's own text (URLs, keys, request ids) is only logged.
/// </summary>
public class AiClient
{
    private readonly IConfiguration _config;
    private readonly ILogger<AiClient> _logger;

    public AiClient(IConfiguration config, ILogger<AiClient> logger)
    {
        _config = config;
        _logger = logger;
    }

    public const string NotSetUp = "AI isn't set up. Add a provider in Atrium's AI settings (Claude, Azure OpenAI, OpenAI or a local Ollama model); everything else here works without it.";

    public virtual bool IsAvailable => AiChatClients.IsConfigured(_config);

    private string Deployment => _config["AzureOpenAI:DeploymentName"] ?? "gpt-4o";

    public virtual Task<string> CompleteAsync(string system, string user, int maxTokens, CancellationToken ct) =>
        RunAsync(new List<ChatMessage> { new SystemChatMessage(system), new UserChatMessage(user) }, maxTokens, ct);

    /// <summary>A prompt over one image (bytes with their MIME type).</summary>
    public virtual Task<string> VisionAsync(byte[] image, string mime, string system, string user, int maxTokens, CancellationToken ct) =>
        RunAsync(new List<ChatMessage>
        {
            new SystemChatMessage(system),
            new UserChatMessage(ChatMessageContentPart.CreateTextPart(user), ChatMessageContentPart.CreateImagePart(new BinaryData(image), mime)),
        }, maxTokens, ct);

    private async Task<string> RunAsync(List<ChatMessage> messages, int maxTokens, CancellationToken ct)
    {
        if (!IsAvailable) throw new UserFacingException(NotSetUp);
        var active = AiChatClients.Active(_config);
        try
        {
            var client = AiChatClients.Create(_config, Deployment, openAiModel: "gpt-4o-mini");
            var options = AzureChatOptions.For(active == "Azure" ? Deployment : null, maxOutputTokens: maxTokens);
            var result = await client.CompleteChatAsync(messages, options, ct);
            return result.Value.Content.Count > 0 ? result.Value.Content[0].Text ?? "" : "";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not UserFacingException)
        {
            _logger.LogWarning(ex, "AI call to {Provider} failed", active);
            throw new UserFacingException($"The AI provider ({active}) didn't answer. Try again in a moment.", ex);
        }
    }
}
