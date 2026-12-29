using JobHunt.Api.Features;

namespace JobHunt.Api;

/// <summary>Job Hunt's own services.</summary>
internal static class AppServices
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<JobAdFetcher>();
        services.AddScoped<DocumentText>();
        services.AddScoped<JobUpcoming>();
        services.AddSingleton<HtmlPdf>();
        services.AddScoped<Transcriber>();
    }
}
