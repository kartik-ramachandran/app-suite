using MeetingManager.Api.Data.Repositories;
using MeetingManager.Api.Services;
using MeetingManager.Api.Services.MeetingCapture;

namespace MeetingManager.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {

        // Calendar, travel, meetings.
        services.AddScoped<CalendarSyncService>();
        services.AddScoped<MeetingWorkspaceService>();
        services.AddScoped<AvailabilityService>();
        services.AddScoped<AvatarAgentService>();

        // Signal (interaction intelligence) and live meetings. Every capture
        // source is registered whether or not it can run here: the registry
        // reports availability so the UI can explain why a source is greyed out.
        services.AddScoped<InteractionService>();
        services.AddScoped<IMeetingCaptureSource, TabCaptureSource>();
        services.AddScoped<IMeetingCaptureSource, NativeBotCaptureSource>();
        services.AddScoped<NativeBotLauncher>();
        services.AddScoped<MeetingBotConfigResolver>();
        services.AddScoped<MeetingCaptureRegistry>();
        services.AddScoped<MeetingSessionService>();
        services.AddScoped<MeetingIntelligenceService>();
        services.AddScoped<KitchenAssistant>();
        services.AddScoped<KitchenRepository>();

        // Prompt operations: pricing, tracing, testing, linting, teams.
        services.AddSingleton<JsonSchemaValidator>();

        // Life tracker.
        services.AddScoped<LifeSafetyService>();
        return services;
    }
}
