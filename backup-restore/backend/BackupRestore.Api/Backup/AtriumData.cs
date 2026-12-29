using System.Text.Json;
using System.Text.RegularExpressions;

namespace BackupRestore.Api.Backup;

/// <summary>
/// Where Atrium keeps the apps' data. Atrium starts every app with APP_DATA_DIR
/// set to that app's own folder inside one data root:
///   &lt;data root&gt;/&lt;slug&gt;/app.db   and the files the app saves next to it.
/// So the parent of this app's APP_DATA_DIR holds every app's folder. Backup:DataRoot
/// overrides that (tests, or running this app by hand).
///
/// Atrium's own settings (settings.json, the sealed AI keys and per-app JWT keys in
/// secrets.json) live in the launcher's userData folder, which is the data root's
/// parent, never inside it: they are not part of a backup.
/// </summary>
public sealed partial class AtriumData
{
    public const string OwnSlug = "backup-restore";

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}$")]
    private static partial Regex SlugPattern();

    public static bool IsValidSlug(string? slug) => slug != null && SlugPattern().IsMatch(slug);

    private readonly IConfiguration _config;

    public AtriumData(IConfiguration config, IHostEnvironment env)
    {
        _config = config;
        var own = config["APP_DATA_DIR"];
        OwnDirectory = Path.GetFullPath(string.IsNullOrWhiteSpace(own) ? Path.Combine(env.ContentRootPath, "app-data") : own);
        Directory.CreateDirectory(OwnDirectory);
        var configured = config["Backup:DataRoot"];
        if (!string.IsNullOrWhiteSpace(configured)) DataRoot = Path.GetFullPath(configured);
        else if (!string.IsNullOrWhiteSpace(own)) DataRoot = Directory.GetParent(Path.TrimEndingDirectorySeparator(OwnDirectory))?.FullName;
        OwnSlugHere = Path.GetFileName(Path.TrimEndingDirectorySeparator(OwnDirectory));
    }

    /// <summary>This app's own data folder: its database, staged restores, rollback copies, keys.</summary>
    public string OwnDirectory { get; }

    /// <summary>The folder holding every app's data folder, or null when this app isn't run by Atrium.</summary>
    public string? DataRoot { get; }

    private string OwnSlugHere { get; }

    public string StagingRoot => Path.Combine(OwnDirectory, "restore-staging");
    public string RollbackRoot => Path.Combine(OwnDirectory, "rollbacks");
    public string WorkRoot => Path.Combine(OwnDirectory, "tmp");

    public bool DataRootFound => DataRoot != null && Directory.Exists(DataRoot);

    /// <summary>The live folder of an app (whether or not it exists yet).</summary>
    public string AppDirectory(string slug)
    {
        if (!IsValidSlug(slug) || DataRoot == null) throw new ArgumentException("Not an app.", nameof(slug));
        return Path.Combine(DataRoot, slug);
    }

    /// <summary>True for this app's own folder, which a backup never contains.</summary>
    public bool IsSelf(string slug) =>
        string.Equals(slug, OwnSlug, StringComparison.OrdinalIgnoreCase) || string.Equals(slug, OwnSlugHere, StringComparison.OrdinalIgnoreCase);

    /// <summary>The app folders in the data root, by slug (this app's own folder left out).</summary>
    public List<string> AppSlugs()
    {
        if (!DataRootFound) return new();
        return Directory.EnumerateDirectories(DataRoot!)
            .Select(Path.GetFileName)
            .Where(s => IsValidSlug(s) && !IsSelf(s!))
            .Select(s => s!)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The app's service and screen ports, used to tell whether it is running.
    /// ATRIUM_APP_PORTS (JSON {"slug":[bePort,fePort]}, when Atrium provides it) wins,
    /// then Apps:Ports:&lt;slug&gt; in configuration, then the ports Atrium's apps are known to use.
    /// </summary>
    public IReadOnlyList<int> PortsOf(string slug)
    {
        var fromAtrium = AtriumPorts();
        if (fromAtrium.TryGetValue(slug, out var a)) return a;
        var configured = _config.GetSection($"Apps:Ports:{slug}").Get<int[]>();
        if (configured is { Length: > 0 }) return configured;
        var single = _config.GetValue<int?>($"Apps:Ports:{slug}");
        if (single is int p) return new[] { p };
        return KnownApps.Find(slug) is { } k ? new[] { k.BePort, k.FePort } : Array.Empty<int>();
    }

    private Dictionary<string, int[]>? _atriumPorts;
    private Dictionary<string, int[]> AtriumPorts()
    {
        if (_atriumPorts != null) return _atriumPorts;
        var raw = _config["ATRIUM_APP_PORTS"];
        var map = new Dictionary<string, int[]>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, int[]>>(raw);
                foreach (var (slug, ports) in parsed ?? new())
                    if (IsValidSlug(slug)) map[slug] = ports.Where(x => x is > 0 and < 65536).ToArray();
            }
            catch (JsonException) { /* ignored: fall back to the other sources */ }
        }
        return _atriumPorts = map;
    }

    public static string TitleOf(string slug) =>
        KnownApps.Find(slug)?.Title ?? string.Join(' ', slug.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    /// <summary>True when <paramref name="path"/> is <paramref name="root"/> or inside it.</summary>
    public static bool IsUnder(string path, string root)
    {
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
        var r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        return p.StartsWith(r, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}

/// <summary>Atrium's apps (APPS.md and launcher/apps.js): titles and ports.</summary>
public static class KnownApps
{
    public sealed record App(string Slug, string Title, int FePort, int BePort);

    private static readonly App[] All =
    {
        new("travel-manager", "Travel Manager", 5273, 5320),
        new("wardrobe-manager", "Wardrobe Manager", 5274, 5321),
        new("inkreel", "InkReel", 5275, 5322),
        new("kitchen-manager", "Kitchen Manager", 5276, 5323),
        new("money-manager", "Money Manager", 5277, 5324),
        new("study-manager", "Study Manager", 5278, 5325),
        new("life-manager", "Life Manager", 5279, 5326),
        new("plant-doctor", "Plant Doctor", 5280, 5330),
        new("card-scanner", "Card Scanner", 5281, 5331),
        new("label-scanner", "Label Scanner", 5282, 5332),
        new("price-checker", "Price Checker", 5283, 5333),
        new("room-redesign", "Room Redesign", 5284, 5334),
        new("email-tasks", "Email Tasks", 5285, 5335),
        new("whiteboard", "Whiteboard Digitizer", 5286, 5336),
        new("event-planner", "Event Planner", 5287, 5337),
        new("book-reader", "Book Reader", 5288, 5338),
        new("meeting-manager", "Meeting Manager", 5289, 5339),
        new("interaction-intelligence", "Interaction Intelligence", 5290, 5340),
        new("prism", "Prism", 5291, 5341),
        new("emmd-studio", "EMMD Studio", 5293, 5343),
        new("cosmos", "Cosmos", 5294, 5344),
        new("research", "Research Lab", 5295, 5345),
        new("agent-hub", "Agent Hub", 5296, 5346),
        new("prompt-studio", "Prompt Studio", 5297, 5347),
        new("media-studio", "Media Studio", 5298, 5348),
        new("content-studio", "Content Studio", 5299, 5349),
        new("kit-builder", "Kit Builder", 5300, 5350),
        new("colony", "Colony", 5301, 5351),
        new("pdf-services", "PDF Services", 5302, 5352),
        new("signature-studio", "Signature Studio", 5304, 5354),
        new("backup-restore", "Backup & Restore", 5313, 5363),
        new("local-models", "Local Models", 5314, 5364),
    };

    public static App? Find(string slug) => All.FirstOrDefault(a => a.Slug == slug);
}
