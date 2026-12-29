using ContentStudio.Api.Models;

namespace ContentStudio.Api.Services;

/// <summary>
/// Which AI service a call should use. The one place that knows about a
/// user's own API keys ("bring your own key"); it used to be copy-pasted, with
/// small differences, into thirteen controllers and services.
/// </summary>
public interface IAIProviderFactory
{
    /// <summary>The platform's providers, behind failover.</summary>
    AIServiceManager Platform { get; }

    /// <summary>
    /// The service for <paramref name="settings"/>: the user's own provider when
    /// they saved one (Azure OpenAI endpoint+key, an OpenAI key, or Bedrock
    /// keys), otherwise <see cref="Platform"/>. <paramref name="requestApiKey"/>
    /// (an OpenAI key sent with the request by older clients) overrides the
    /// saved settings. <paramref name="model"/> is the user's model choice.
    /// </summary>
    IAIService ForUser(UserAiSettings? settings, string? requestApiKey = null, string? model = null);

    /// <summary><see cref="ForUser(UserAiSettings?, string?, string?)"/> after loading the user's saved settings.</summary>
    Task<IAIService> ForUserAsync(string? userId, string? requestApiKey = null, string? model = null, CancellationToken ct = default);

    /// <summary>
    /// The user's saved settings with their keys decrypted, ready for
    /// <see cref="ForUser(UserAiSettings?, string?, string?)"/>. Holds secrets:
    /// never return or log it. (Read them here, not from the DbSet, which holds
    /// ciphertext.)
    /// </summary>
    Task<UserAiSettings?> GetSettingsAsync(string? userId, CancellationToken ct = default);

    /// <summary>True when <see cref="ForUser(UserAiSettings?, string?, string?)"/> would return the user's own provider.</summary>
    bool HasOwnProvider(UserAiSettings? settings, string? requestApiKey = null);
}

public sealed class AIProviderFactory : IAIProviderFactory
{
    private readonly UserAiSettingsStore _settings;
    private readonly IConfiguration _config;
    private readonly ILoggerFactory _loggers;
    private readonly IAIUsageRecorder _usage;

    public AIProviderFactory(AIServiceManager platform, UserAiSettingsStore settings, IConfiguration config, ILoggerFactory loggers, IAIUsageRecorder usage)
    {
        Platform = platform;
        _settings = settings;
        _config = config;
        _loggers = loggers;
        _usage = usage;
    }

    public AIServiceManager Platform { get; }

    public async Task<IAIService> ForUserAsync(string? userId, string? requestApiKey = null, string? model = null, CancellationToken ct = default)
    {
        return ForUser(await GetSettingsAsync(userId, ct), requestApiKey, model);
    }

    public Task<UserAiSettings?> GetSettingsAsync(string? userId, CancellationToken ct = default) => _settings.LoadAsync(userId, ct);

    public bool HasOwnProvider(UserAiSettings? settings, string? requestApiKey = null) =>
        !string.IsNullOrWhiteSpace(requestApiKey) || Choose(settings) != Own.None;

    private enum Own { None, Azure, OpenAI, Bedrock }

    private static bool HasAzure(UserAiSettings s) =>
        !string.IsNullOrWhiteSpace(s.AzureOpenAiEndpoint) && !string.IsNullOrWhiteSpace(s.AzureOpenAiKey);
    private static bool HasOpenAI(UserAiSettings s) => !string.IsNullOrWhiteSpace(s.OpenAiKey);
    private static bool HasBedrock(UserAiSettings s) =>
        !string.IsNullOrWhiteSpace(s.BedrockAccessKey) && !string.IsNullOrWhiteSpace(s.BedrockSecretKey);

    /// <summary>The user's explicit provider choice when its keys are present; otherwise the first complete set (Azure, OpenAI, Bedrock).</summary>
    private static Own Choose(UserAiSettings? s)
    {
        if (s == null) return Own.None;
        switch (s.Provider?.ToLowerInvariant())
        {
            case "azureopenai" when HasAzure(s): return Own.Azure;
            case "openai" when HasOpenAI(s): return Own.OpenAI;
            case "bedrock" when HasBedrock(s): return Own.Bedrock;
        }
        if (HasAzure(s)) return Own.Azure;
        if (HasOpenAI(s)) return Own.OpenAI;
        if (HasBedrock(s)) return Own.Bedrock;
        return Own.None;
    }

    public IAIService ForUser(UserAiSettings? settings, string? requestApiKey = null, string? model = null)
    {
        model ??= settings?.ModelId;
        IAIService? own;

        if (!string.IsNullOrWhiteSpace(requestApiKey))
        {
            own = OpenAI(requestApiKey, model);
        }
        else
        {
            own = Choose(settings) switch
            {
                Own.Azure => new AzureOpenAIService(
                    settings!.AzureOpenAiEndpoint, settings.AzureOpenAiKey,
                    settings.AzureOpenAiDeployment ?? model ?? AiModelDefaults.AzureDeployment(_config),
                    _loggers.CreateLogger<AzureOpenAIService>(), guardEndpoint: true),
                Own.OpenAI => OpenAI(settings!.OpenAiKey!, model),
                Own.Bedrock => new BedrockService(settings!.BedrockAccessKey, settings.BedrockSecretKey, settings.BedrockRegion,
                    _config, _loggers.CreateLogger<BedrockService>()),
                _ => null,
            };
        }

        if (own == null) return Platform;

        // Same failover/accounting wrapper as the platform, with only the user's
        // provider in it: their key is used, or the call fails — it does not
        // silently fall back to the platform's (billed) providers.
        return new AIServiceManager(new[] { own }, _loggers.CreateLogger<AIServiceManager>(), _config, _usage);
    }

    private OpenAIService OpenAI(string apiKey, string? model)
    {
        // A model id that isn't an OpenAI one (e.g. a Bedrock id saved earlier) falls back to the default.
        var known = AiModelDefaults.OpenAIModels(_config);
        var chosen = model != null && (known.Contains(model) || model.StartsWith("gpt", StringComparison.OrdinalIgnoreCase) || (model.Length > 1 && model[0] == 'o' && char.IsDigit(model[1])))
            ? model
            : AiModelDefaults.OpenAIChat(_config);
        return new OpenAIService(apiKey, chosen, _config, _loggers.CreateLogger<OpenAIService>());
    }
}
