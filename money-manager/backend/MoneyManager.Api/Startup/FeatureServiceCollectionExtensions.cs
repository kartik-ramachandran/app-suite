using MoneyManager.Api.Data.Repositories;
using MoneyManager.Api.Services;
using MoneyManager.Api.Services.Chat;

namespace MoneyManager.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {

        // Main chat and DocAgent.
        services.AddScoped<AttachmentExtractor>();
        services.AddScoped<KitchenAssistant>();
        services.AddScoped<KitchenRepository>();
        services.AddSingleton<NotificationBroker>();
        services.AddScoped<JobLogService>();
        services.AddSingleton<WebhookDispatcher>();

        // Life tracker.
        services.AddScoped<LifeSafetyService>();
        services.AddScoped<NextActionService>();
        return services;
    }
}
