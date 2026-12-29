using ContentStudio.Api.Services;

namespace ContentStudio.Api.Startup;

public static class AiServiceCollectionExtensions
{
    /// <summary>
    /// AI providers, the failover manager that fronts them, the per-user
    /// provider factory, usage accounting, and the services built on them.
    ///
    /// Providers, in failover order: Claude, Azure OpenAI, OpenAI, Amazon Bedrock and Ollama.
    /// Each reports IsAvailable=false until its settings are filled in (Ollama: until
    /// Ollama:Enabled=true). AI:PreferredProvider moves one to the front.
    /// </summary>
    public static IServiceCollection AddAiProviders(this IServiceCollection services, IConfiguration config)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<IAIUsageRecorder, AIUsageRecorder>();

        services.AddScoped<ClaudeService>();

        services.AddScoped<BedrockService>();
        services.AddScoped<OpenAIService>();
        services.AddScoped<AzureOpenAIService>();

        services.AddScoped<OllamaService>();

        // AzureOpenAI:NewGenerationModel (bool, optional): force gpt-5/o-series request shaping
        // for a deployment whose name doesn't reveal the model. Null = detect from the name.
        AzureChatOptions.NewGenerationOverride = config.GetValue<bool?>("AzureOpenAI:NewGenerationModel");

        services.AddScoped<AIServiceManager>(sp =>
        {
            var providers = new List<IAIService>
            {
                sp.GetRequiredService<ClaudeService>(),
                sp.GetRequiredService<AzureOpenAIService>(),
                sp.GetRequiredService<OpenAIService>(),
                sp.GetRequiredService<BedrockService>(),
            };
            providers.Add(sp.GetRequiredService<OllamaService>());
            return new AIServiceManager(providers,
                sp.GetRequiredService<ILogger<AIServiceManager>>(),
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<IAIUsageRecorder>());
        });
        services.AddScoped<IAIService>(sp => sp.GetRequiredService<AIServiceManager>());
        services.AddScoped<UserAiSettingsStore>();
        services.AddScoped<IAIProviderFactory, AIProviderFactory>();

        services.AddScoped<AzureVisionService>();
        services.AddScoped<ModelExecutionService>();
        return services;
    }
}
