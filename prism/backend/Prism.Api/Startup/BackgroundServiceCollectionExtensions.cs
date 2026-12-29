using Prism.Api.Services;

namespace Prism.Api.Startup;

public static class BackgroundServiceCollectionExtensions
{
    /// <summary>Hosted services and the queues that feed them.</summary>
    public static IServiceCollection AddBackgroundWork(this IServiceCollection services)
    {
        // Every hosted-service loop below catches and logs its own per-iteration
        // failures, and treats cancellation as shutdown only when the stopping
        // token fired. So nothing is expected to escape ExecuteAsync; Ignore is a
        // backstop that keeps one non-critical worker's unexpected bug from
        // stopping the whole web app (the .NET default, StopHost, would).
        services.Configure<HostOptions>(o =>
            o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore);

        // Prism: bounded queue (Prism:QueueCapacity, Prism:MaxConcurrency) and
        // results kept under the data directory.
        services.AddSingleton<PrismJobQueue>();
        services.AddSingleton<PrismResultStore>();
        services.AddHostedService<PrismWorker>();
        return services;
    }
}
