using Cosmos.Api.Data.Repositories;
using Cosmos.Api.Services;

namespace Cosmos.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {
        services.AddScoped<KnowledgeWeaverService>();
        services.AddScoped<KnowledgeBackfillService>();
        services.AddSingleton<AtriumAppsSource>();
        // Folders on this computer, read into the graph in the background (Settings → Knowledge in Atrium).
        services.AddSingleton<KnowledgeFolderScanner>();
        services.AddHostedService(sp => sp.GetRequiredService<KnowledgeFolderScanner>());
        services.AddScoped<KitchenAssistant>();
        services.AddScoped<KitchenRepository>();

        // Life tracker.
        services.AddScoped<LifeSafetyService>();
        return services;
    }
}
