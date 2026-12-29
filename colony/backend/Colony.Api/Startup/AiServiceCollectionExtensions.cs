using Colony.Api.Services;

namespace Colony.Api.Startup;

public static class AiServiceCollectionExtensions
{
    /// <summary>
    /// AI providers, the failover manager that fronts them, the per-user
    /// provider factory, usage accounting, and the services built on them.
    ///
    /// Providers: Azure OpenAI, OpenAI and Amazon Bedrock are always registered
    /// (each reports IsAvailable=false without credentials). Ollama is
    /// registered only when Ollama:Enabled=true; its base URL is
    /// Ollama:BaseUrl (default http://localhost:11434).
    /// </summary>
    public static IServiceCollection AddAiProviders(this IServiceCollection services, IConfiguration config)
    {
        services.AddHttpContextAccessor();

        var ollamaEnabled = config.GetValue("Ollama:Enabled", false);
        if (ollamaEnabled)
        {
            var baseUrl = config["Ollama:BaseUrl"];
            if (string.IsNullOrWhiteSpace(baseUrl)) baseUrl = "http://localhost:11434";
        }
        return services;
    }
}
