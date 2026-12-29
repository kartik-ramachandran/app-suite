namespace InteractionIntel.Api.Services;

/// <summary>
/// Default model ids, read from configuration with the fallbacks below. These
/// are the only model-name literals in the code; controllers and services
/// ask here (or let the provider use its default) instead of hard-coding one.
///
/// Configuration keys (see appsettings.example.json):
///   OpenAI:DefaultModel, OpenAI:VisionModel, OpenAI:TranscriptionModel,
///   OpenAI:ModerationModel, OpenAI:ImageModel, OpenAI:Models
///   AzureOpenAI:DeploymentName
///   AWS:Bedrock:DefaultModel
///   Ollama:DefaultModel, Ollama:VisionModel
/// </summary>
public static class AiModelDefaults
{
    public const string OpenAIChatFallback = "gpt-5.4";
    public const string OpenAIVisionFallback = "gpt-4o-mini";
    public const string OpenAITranscriptionFallback = "whisper-1";
    public const string OpenAIModerationFallback = "omni-moderation-latest";
    public const string OpenAIImageFallback = "dall-e-3";
    public const string AzureDeploymentFallback = "gpt-4o";
    public const string BedrockFallback = "au.anthropic.claude-sonnet-4-6";
    public const string OllamaFallback = "llama3.1";
    /// <summary>Model a test suite runs on when neither the suite nor its prompt names one.</summary>
    public const string TestSuiteFallback = "gpt-4o-mini";

    public static readonly string[] OpenAIModelsFallback =
        { "gpt-5.4", "gpt-5", "gpt-4.1", "gpt-4.1-mini", "gpt-4o", "gpt-4o-mini" };

    private static string Read(IConfiguration config, string key, string fallback)
    {
        var value = config[key];
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    public static string OpenAIChat(IConfiguration c) => Read(c, "OpenAI:DefaultModel", OpenAIChatFallback);
    public static string OpenAIVision(IConfiguration c) => Read(c, "OpenAI:VisionModel", OpenAIVisionFallback);
    public static string OpenAITranscription(IConfiguration c) => Read(c, "OpenAI:TranscriptionModel", OpenAITranscriptionFallback);
    public static string OpenAIModeration(IConfiguration c) => Read(c, "OpenAI:ModerationModel", OpenAIModerationFallback);
    public static string OpenAIImage(IConfiguration c) => Read(c, "OpenAI:ImageModel", OpenAIImageFallback);
    public static string AzureDeployment(IConfiguration c) => Read(c, "AzureOpenAI:DeploymentName", AzureDeploymentFallback);
    public static string Bedrock(IConfiguration c) => Read(c, "AWS:Bedrock:DefaultModel", BedrockFallback);
    public static string Ollama(IConfiguration c) => Read(c, "Ollama:DefaultModel", OllamaFallback);
    public static string? OllamaVision(IConfiguration c) => string.IsNullOrWhiteSpace(c["Ollama:VisionModel"]) ? null : c["Ollama:VisionModel"]!.Trim();

    public static List<string> OpenAIModels(IConfiguration c) =>
        c.GetSection("OpenAI:Models").Get<List<string>>() is { Count: > 0 } list ? list : OpenAIModelsFallback.ToList();
}
