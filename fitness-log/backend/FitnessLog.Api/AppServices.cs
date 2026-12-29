using FitnessLog.Api.Features;

namespace FitnessLog.Api;

/// <summary>Fitness Log's own services.</summary>
internal static class AppServices
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<KitchenMeals>();
    }
}
