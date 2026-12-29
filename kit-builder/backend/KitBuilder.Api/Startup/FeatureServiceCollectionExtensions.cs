using KitBuilder.Api.Services;

namespace KitBuilder.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {

        // Chains, knowledge graph, agents, MCP and orchestration.
        services.AddScoped<ChainExecutionService>();
        services.AddScoped<WebSearchService>();
        services.AddScoped<AgentRunnerService>();
        services.AddScoped<CompanyService>();
        services.AddScoped<WorkspaceService>();
        return services;
    }
}
