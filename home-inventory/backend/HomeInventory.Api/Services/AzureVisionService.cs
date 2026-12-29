using OpenAI.Chat;

namespace HomeInventory.Api.Services;

/// <summary>
/// The app's AI client for photos and text: Claude, Azure OpenAI, OpenAI or a
/// local Ollama model, whichever Atrium configured (AiChatClients /
/// AI:PreferredProvider). Images are analysed in memory and never stored here.
/// </summary>
public class AzureVisionService
{
    private readonly string _azureDeployment;
    private readonly IConfiguration _configuration;

    public AzureVisionService(IConfiguration configuration)
    {
        _azureDeployment = configuration["AzureOpenAI:DeploymentName"] ?? "gpt-4o";
        _configuration = configuration;
    }

    /// <summary>True when any provider is configured.</summary>
    public bool IsAvailable => AiChatClients.IsConfigured(_configuration);

    private ChatClient CreateClient() => AiChatClients.Create(_configuration, _azureDeployment, openAiModel: "gpt-4o-mini");

    private ChatCompletionOptions Options(int maxTokens) =>
        AzureChatOptions.For(AiChatClients.Active(_configuration) == "Azure" ? _azureDeployment : null, maxOutputTokens: maxTokens);

    /// <summary>Run a vision prompt over one image (a data: URI or raw base64). Returns the model's text.</summary>
    public async Task<string> AnalyzeAsync(string base64Image, string systemPrompt, string userPrompt, int maxTokens = 600, CancellationToken ct = default)
    {
        if (!IsAvailable) throw new InvalidOperationException("AI is not configured.");

        var comma = base64Image.IndexOf(',');
        var mime = "image/jpeg";
        if (base64Image.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 5)
        {
            var header = base64Image[5..comma];
            var semi = header.IndexOf(';');
            if (semi > 0) mime = header[..semi];
        }
        var bytes = Convert.FromBase64String(comma >= 0 ? base64Image[(comma + 1)..] : base64Image);

        var messages = new List<ChatMessage>
        {
            new SystemChatMessage(systemPrompt),
            new UserChatMessage(new[]
            {
                ChatMessageContentPart.CreateTextPart(userPrompt),
                ChatMessageContentPart.CreateImagePart(new BinaryData(bytes), mime),
            }),
        };
        var result = await CreateClient().CompleteChatAsync(messages, Options(maxTokens), ct);
        return result.Value.Content.Count > 0 ? result.Value.Content[0].Text ?? string.Empty : string.Empty;
    }
}
