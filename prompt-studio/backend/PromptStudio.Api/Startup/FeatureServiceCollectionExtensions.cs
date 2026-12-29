using PromptStudio.Api.Services;

namespace PromptStudio.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {

        // Chains, knowledge graph, agents, MCP and orchestration.
        services.AddScoped<ChainExecutionService>();
        services.AddScoped<WebSearchService>();
        services.AddSingleton<NotificationBroker>();

        // Prompt operations: pricing, tracing, testing, linting, teams.
        services.AddSingleton<JsonSchemaValidator>();
        services.AddScoped<TestSuiteRunner>();
        services.AddScoped<PromptLinter>();
        services.AddScoped<TeamService>();
        return services;
    }
}
