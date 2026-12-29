using System.Text.Json;
using System.Text.RegularExpressions;

namespace People.Api.Services.Atrium;

/// <summary>One Atrium app: where its screens live and where it starts.</summary>
public sealed record AtriumApp(string Slug, string Title, int FePort, int BePort, string HomePath);

/// <summary>
/// The other Atrium apps: their names, ports and data folders.
///
/// Under Atrium every app keeps its own SQLite database at
/// &lt;data root&gt;/&lt;slug&gt;/app.db, and this app's own folder is APP_DATA_DIR, so
/// its parent holds them all (launcher/processes.js). Ports come from a built-in
/// list of the suite's apps; when this app runs from the source tree, any other
/// app folder next to it (frontend/vite.config.ts plus the backend's
/// launchSettings.json) is picked up too, the same way Atrium reads them.
/// </summary>
public static partial class AtriumApps
{
    public const string DatabaseFile = "app.db";
    public const string OwnSlug = "people";

    private static readonly AtriumApp[] Known =
    [
        new("travel-manager", "Travel Manager", 5273, 5320, "/"),
        new("wardrobe-manager", "Wardrobe Manager", 5274, 5321, "/"),
        new("inkreel", "InkReel", 5275, 5322, "/"),
        new("kitchen-manager", "Kitchen Manager", 5276, 5323, "/kitchen"),
        new("money-manager", "Money Manager", 5277, 5324, "/bills"),
        new("study-manager", "Study Manager", 5278, 5325, "/study"),
        new("life-manager", "Life Manager", 5279, 5326, "/life-tracker"),
        new("plant-doctor", "Plant Doctor", 5280, 5330, "/plant-doctor"),
        new("card-scanner", "Card Scanner", 5281, 5331, "/card-scanner"),
        new("label-scanner", "Label Scanner", 5282, 5332, "/label-scanner"),
        new("price-checker", "Price Checker", 5283, 5333, "/price-checker"),
        new("room-redesign", "Room Redesign", 5284, 5334, "/room-redesign"),
        new("email-tasks", "Email Tasks", 5285, 5335, "/email-tasks"),
        new("whiteboard", "Whiteboard Digitizer", 5286, 5336, "/whiteboard"),
        new("event-planner", "Event Planner", 5287, 5337, "/event-planner"),
        new("book-reader", "Book Reader", 5288, 5338, "/book-reader"),
        new("meeting-manager", "Meeting Manager", 5289, 5339, "/calendar"),
        new("interaction-intelligence", "Interaction Intelligence", 5290, 5340, "/interaction-intelligence"),
        new("prism", "Prism", 5291, 5341, "/prism"),
        new("emmd-studio", "EMMD Studio", 5293, 5343, "/emmd"),
        new("cosmos", "Cosmos", 5294, 5344, "/cosmos"),
        new("research", "Research Lab", 5295, 5345, "/research"),
        new("agent-hub", "Agent Hub", 5296, 5346, "/agents"),
        new("prompt-studio", "Prompt Studio", 5297, 5347, "/prompts"),
        new("media-studio", "Media Studio", 5298, 5348, "/media-studio"),
        new("content-studio", "Content Studio", 5299, 5349, "/content-studio"),
        new("kit-builder", "Kit Builder", 5300, 5350, "/kit-builder"),
        new("colony", "Colony", 5301, 5351, "/colony"),
        new("pdf-services", "PDF Services", 5302, 5352, "/"),
        new("signature-studio", "Signature Studio", 5304, 5354, "/"),
        new("today", "Today", 5305, 5355, "/"),
        new("people", "People", 5306, 5356, "/"),
    ];

    private static readonly Lazy<Dictionary<string, AtriumApp>> All = new(Build);

    /// <summary>The folder that holds every app's data folder, or null when this app isn't run by Atrium.</summary>
    public static string? DataRoot()
    {
        var own = Environment.GetEnvironmentVariable("APP_DATA_DIR");
        if (string.IsNullOrWhiteSpace(own)) return null;
        return Directory.GetParent(Path.GetFullPath(own).TrimEnd('\\', '/'))?.FullName;
    }

    /// <summary>The sibling app's database file (it may not exist), or null outside Atrium or for an unsafe slug.</summary>
    public static string? DatabasePath(string slug)
    {
        if (!IsSlug(slug)) return null;
        var root = DataRoot();
        return root is null ? null : Path.Combine(root, slug, DatabaseFile);
    }

    /// <summary>Slugs of the sibling data folders that hold a database, this app's own excluded.</summary>
    public static IReadOnlyList<string> SiblingSlugs()
    {
        var root = DataRoot();
        if (root is null || !Directory.Exists(root)) return [];
        var own = Path.GetFileName(Path.GetFullPath(Environment.GetEnvironmentVariable("APP_DATA_DIR")!).TrimEnd('\\', '/'));
        return Directory.GetDirectories(root)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(s => IsSlug(s) && !string.Equals(s, own, StringComparison.OrdinalIgnoreCase) && s != OwnSlug)
            .Where(s => File.Exists(Path.Combine(root, s, DatabaseFile)))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    public static AtriumApp? Find(string slug) => All.Value.TryGetValue(slug, out var a) ? a : null;

    /// <summary>A display name for any slug, known or not: "home-garage" → "Home Garage".</summary>
    public static string TitleOf(string slug) => Find(slug)?.Title ?? Humanize(slug);

    private static string Humanize(string slug) =>
        string.Join(' ', slug.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    public static bool IsSlug(string? slug) => slug is { Length: > 0 and <= 60 } && SlugShape().IsMatch(slug);

    /// <summary>
    /// A route another app stored for one of its items, if it is a plain path on
    /// that app ("/bills?id=3"); anything else (a full URL, "//host", a backslash,
    /// a script) is refused, so a link can only ever point at the app itself.
    /// </summary>
    public static string? SafePath(string? route)
    {
        if (string.IsNullOrWhiteSpace(route)) return null;
        var r = route.Trim();
        if (r.Length > 300 || !r.StartsWith('/') || r.StartsWith("//", StringComparison.Ordinal)) return null;
        return SafeRoute().IsMatch(r) ? r : null;
    }

    private static Dictionary<string, AtriumApp> Build()
    {
        var map = Known.ToDictionary(a => a.Slug, StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var found in FromSourceTree(AppContext.BaseDirectory))
                map[found.Slug] = map.TryGetValue(found.Slug, out var known)
                    ? known with { FePort = found.FePort, BePort = found.BePort }
                    : found;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* not run from the source tree */ }
        return map;
    }

    /// <summary>The repository root when running from source (…/&lt;repo&gt;/people/backend/People.Api/bin/…).</summary>
    private static string? RepoRoot(string start)
    {
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "launcher", "apps.js"))) return dir.FullName;
        return null;
    }

    /// <summary>Apps in the source tree, with the ports their own config files name.</summary>
    public static IEnumerable<AtriumApp> FromSourceTree(string start)
    {
        var repo = RepoRoot(start);
        if (repo is null) yield break;
        foreach (var dir in Directory.GetDirectories(repo))
        {
            var slug = Path.GetFileName(dir);
            if (!IsSlug(slug)) continue;
            var vite = Path.Combine(dir, "frontend", "vite.config.ts");
            var backend = Path.Combine(dir, "backend");
            if (!File.Exists(vite) || !Directory.Exists(backend)) continue;
            var fe = VitePort().Match(File.ReadAllText(vite));
            int? be = null;
            foreach (var project in Directory.GetDirectories(backend))
            {
                var ls = Path.Combine(project, "Properties", "launchSettings.json");
                if (File.Exists(ls) && (be = LaunchPort(File.ReadAllText(ls))) != null) break;
            }
            if (fe.Success && be is { } bp)
                yield return new AtriumApp(slug, Humanize(slug), int.Parse(fe.Groups[1].Value), bp, "/");
        }
    }

    private static int? LaunchPort(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
            if (!doc.RootElement.TryGetProperty("profiles", out var profiles)) return null;
            foreach (var p in profiles.EnumerateObject())
                if (p.Value.TryGetProperty("applicationUrl", out var url) && LocalPort().Match(url.GetString() ?? "") is { Success: true } m)
                    return int.Parse(m.Groups[1].Value);
        }
        catch (JsonException) { }
        return null;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*$")]
    private static partial Regex SlugShape();
    [GeneratedRegex(@"^/[A-Za-z0-9\-._~/?=&%:+]*$")]
    private static partial Regex SafeRoute();
    [GeneratedRegex(@"port:\s*(\d+)")]
    private static partial Regex VitePort();
    [GeneratedRegex(@"localhost:(\d+)")]
    private static partial Regex LocalPort();
}
