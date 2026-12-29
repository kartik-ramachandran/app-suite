using ContractExplainer.Api.Features;

namespace ContractExplainer.Api;

/// <summary>Contract Explainer's own services.</summary>
internal static class AppServices
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<ContractReader>();
        services.AddScoped<ContractAnalyzer>();
    }
}
