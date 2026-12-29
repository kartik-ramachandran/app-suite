using AgentHub.Api.Services;
using AgentHub.Api.Services.Chat;

namespace AgentHub.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {

        // Chains, knowledge graph, agents, MCP and orchestration.
        services.AddScoped<ChainExecutionService>();
        services.AddScoped<McpRegistryService>();
        services.AddScoped<McpClientService>();
        services.AddScoped<ToolRegistry>();
        services.AddScoped<OrchestrationService>();
        services.AddScoped<WebSearchService>();
        services.AddScoped<AgentRunnerService>();

        // Main chat and DocAgent.
        services.AddScoped<AttachmentExtractor>();
        services.AddScoped<ChatCommandHandler>();
        services.AddScoped<ChatContextBuilder>();

        // Calendar, travel, meetings.
        services.AddScoped<CalendarSyncService>();
        services.AddScoped<TravelIntelligenceService>();
        services.AddScoped<FlightPriceService>();
        services.AddScoped<ContentGenerationService>();

        // Snappdf.
        services.AddScoped<PdfAI.API.Services.DocumentExtractionService>();
        services.AddScoped<PdfAI.API.Services.DocumentConversionService>();
        services.AddScoped<PdfAI.API.Services.PdfProcessingService>();
        services.AddScoped<PdfAI.API.Services.PdfOverlayService>();
        services.AddScoped<PdfAI.API.Services.PdfCompareService>();
        services.AddScoped<PdfAI.API.Services.PdfFormService>();
        services.AddScoped<PdfAI.API.Services.PdfRedactionService>();
        services.AddScoped<PdfAI.API.Services.PdfArchiveService>();
        services.AddScoped<PdfAI.API.Services.ValidationAgentService>();

        // Signal (interaction intelligence) and live meetings. Every capture
        // source is registered whether or not it can run here: the registry
        // reports availability so the UI can explain why a source is greyed out.
        services.AddScoped<InteractionService>();
        services.AddSingleton<NotificationBroker>();
        services.AddScoped<JobLogService>();
        services.AddSingleton<WebhookDispatcher>();

        // Prompt operations: pricing, tracing, testing, linting, teams.
        services.AddSingleton<JsonSchemaValidator>();
        services.AddScoped<PromptLinter>();
        services.AddScoped<TeamService>();
        return services;
    }
}
