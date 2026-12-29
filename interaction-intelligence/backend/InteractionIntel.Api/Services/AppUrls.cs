namespace InteractionIntel.Api.Services;

/// <summary>
/// Where this install is reachable. Self-hosters set <c>App:PublicUrl</c> to the
/// address people type into a browser (the SPA origin); it defaults to the Vite
/// dev server so a fresh clone works without configuration.
/// </summary>
public static class AppUrls
{
    public const string DefaultPublicUrl = "http://localhost:5290";

    public static string PublicUrl(IConfiguration config)
    {
        foreach (var key in new[] { "App:PublicUrl", "Frontend:BaseUrl" })
        {
            var v = config[key];
            if (!string.IsNullOrWhiteSpace(v)) return v.Trim().TrimEnd('/');
        }
        return DefaultPublicUrl;
    }

    /// <summary>An absolute link into the SPA, e.g. <c>Link(config, "/dashboard")</c>.</summary>
    public static string Link(IConfiguration config, string path)
        => PublicUrl(config) + (path.StartsWith('/') ? path : "/" + path);
}
