using MediaStudio.Api.Services;

namespace MediaStudio.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {

        // Prompt operations: pricing, tracing, testing, linting, teams.
        services.AddSingleton<JsonSchemaValidator>();
        services.AddScoped<PromptLinter>();
        services.AddScoped<TeamService>();
        return services;
    }
}
