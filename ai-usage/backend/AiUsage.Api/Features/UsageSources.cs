using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using AiUsage.Api.Data;

namespace AiUsage.Api.Features;

/// <summary>One Atrium app and whether its usage could be read.</summary>
/// <param name="State">ok | no-usage-table (the app doesn't record AI usage) | not-set-up (no database yet) | unreadable</param>
public sealed record AppStatus(string Slug, string Title, string State, string? Note, int Calls);

/// <summary>
/// Reads every other Atrium app's AI usage records, read-only. Each app keeps its
/// own SQLite database at &lt;data root&gt;/&lt;app&gt;/app.db, side by side with this
/// one. Apps whose AI client records usage write one row per call to a
/// "PromptTraces" table (the generated apps' AIUsageRecorder and
/// ModelExecutionService; the newer hand-built apps' AiText): CreatedAt,
/// TotalTokens and, where present, UserId, PromptName/Feature, Provider, Model,
/// InputTokens and OutputTokens. An app without that table is listed as
/// "doesn't record usage". Only each app's local owner's rows are read, and only
/// for this app's own local owner (the same person under Atrium).
/// </summary>
public sealed class UsageSources
{
    private readonly IConfiguration _config;
    private readonly AppDbContext _db;
    private readonly ILogger<UsageSources> _logger;

    public UsageSources(IConfiguration config, AppDbContext db, ILogger<UsageSources> logger)
    { _config = config; _db = db; _logger = logger; }

    /// <summary>Titles of the Atrium apps (launcher/apps.js and tools/standalone/manifest.json); others are title-cased from their folder.</summary>
    private static readonly Dictionary<string, string> Titles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["travel-manager"] = "Travel Manager", ["wardrobe-manager"] = "Wardrobe Manager", ["inkreel"] = "InkReel", ["pdf-services"] = "PDF Services",
        ["signature-studio"] = "Signature Studio", ["kitchen-manager"] = "Kitchen Manager", ["money-manager"] = "Money Manager",
        ["study-manager"] = "Study Manager", ["life-manager"] = "Life Manager", ["plant-doctor"] = "Plant Doctor", ["card-scanner"] = "Card Scanner",
        ["label-scanner"] = "Label Scanner", ["price-checker"] = "Price Checker", ["room-redesign"] = "Room Redesign", ["email-tasks"] = "Email Tasks",
        ["whiteboard"] = "Whiteboard Digitizer", ["event-planner"] = "Event Planner", ["book-reader"] = "Book Reader", ["meeting-manager"] = "Meeting Manager",
        ["interaction-intelligence"] = "Interaction Intelligence", ["prism"] = "Prism", ["emmd-studio"] = "EMMD Studio", ["cosmos"] = "Cosmos",
        ["research"] = "Research Lab", ["agent-hub"] = "Agent Hub", ["prompt-studio"] = "Prompt Studio", ["media-studio"] = "Media Studio",
        ["content-studio"] = "Content Studio", ["kit-builder"] = "Kit Builder", ["colony"] = "Colony", ["subscriptions"] = "Subscriptions",
        ["tax-pack"] = "Tax Pack", ["ai-usage"] = "AI Usage",
    };

    public static string TitleOf(string slug) =>
        Titles.TryGetValue(slug, out var t) ? t : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(slug.Replace('-', ' ').Replace('_', ' '));

    private static readonly Regex SafeSlug = new("^[A-Za-z0-9][A-Za-z0-9._-]{0,80}$", RegexOptions.Compiled);

    public async Task<bool> SharesOtherAppsAsync(string userId, CancellationToken ct)
    {
        if (!Middleware.LocalMode.IsEnabled(_config)) return false;
        return await _db.Users.AnyAsync(u => u.Id == userId && u.Email == Middleware.LocalMode.OwnerEmail, ct);
    }

    public sealed record Result(bool Shared, List<UsageRow> Rows, List<AppStatus> Apps);

    public async Task<Result> ReadAsync(string userId, DateTime from, DateTime to, CancellationToken ct)
    {
        var rows = new List<UsageRow>();
        var apps = new List<AppStatus>();
        if (!await SharesOtherAppsAsync(userId, ct)) return new Result(false, rows, apps);

        var root = AppData.SiblingsRoot(_config);
        if (root == null || !Directory.Exists(root)) return new Result(true, rows, apps);
        var self = AppData.OwnSlug(_config);
        foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var slug = Path.GetFileName(dir);
            if (string.Equals(slug, self, StringComparison.OrdinalIgnoreCase) || !SafeSlug.IsMatch(slug)) continue;
            apps.Add(ReadApp(slug, Path.Combine(dir, "app.db"), from, to, rows));
        }
        return new Result(true, rows, apps.OrderBy(a => a.Title, StringComparer.OrdinalIgnoreCase).ToList());
    }

    private AppStatus ReadApp(string slug, string path, DateTime from, DateTime to, List<UsageRow> rows)
    {
        var title = TitleOf(slug);
        using var db = SiblingDb.OpenFile(slug, path);
        if (db == null) return new AppStatus(slug, title, "not-set-up", "Not opened yet: no data.", 0);
        var cols = db.Columns("PromptTraces");
        if (!cols.Contains("CreatedAt") || !cols.Contains("TotalTokens"))
            return new AppStatus(slug, title, "no-usage-table", "Doesn't record AI usage.", 0);
        try
        {
            string Col(string name, string fallback) => cols.Contains(name) ? $"\"{name}\"" : fallback;
            var feature = cols.Contains("Feature") ? $"COALESCE(\"Feature\", {Col("PromptName", "NULL")})" : Col("PromptName", "NULL");
            var day = "substr(CAST(\"CreatedAt\" AS TEXT), 1, 10)";
            var owner = cols.Contains("UserId") ? db.OwnerId() : null;
            if (cols.Contains("UserId") && owner == null) return new AppStatus(slug, title, "ok", null, 0);
            var where = $"{day} >= $from AND {day} <= $to" + (owner != null ? " AND CAST(\"UserId\" AS TEXT) = $owner" : "");
            using var cmd = db.Command($@"
                SELECT {day}, {feature}, {Col("Provider", "NULL")}, {Col("Model", "NULL")}, COUNT(*),
                       SUM({Col("InputTokens", "0")}), SUM({Col("OutputTokens", "0")}), SUM(""TotalTokens"")
                FROM ""PromptTraces"" WHERE {where}
                GROUP BY 1, 2, 3, 4",
                ("$from", from.ToString("yyyy-MM-dd")), ("$to", to.ToString("yyyy-MM-dd")), ("$owner", owner));
            using var r = cmd.ExecuteReader();
            var calls = 0;
            while (r.Read())
            {
                string? Text(int i) => r.IsDBNull(i) ? null : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture);
                long Num(int i) => r.IsDBNull(i) ? 0 : Convert.ToInt64(r.GetValue(i), CultureInfo.InvariantCulture);
                var row = new UsageRow
                {
                    App = slug, Day = Text(0) ?? "", Feature = Trim(Text(1)), Provider = Trim(Text(2)), Model = Trim(Text(3)),
                    Calls = (int)Num(4), InputTokens = Num(5), OutputTokens = Num(6), TotalTokens = Num(7),
                };
                if (row.TotalTokens == 0 && row.InputTokens + row.OutputTokens > 0) row.TotalTokens = row.InputTokens + row.OutputTokens;
                calls += row.Calls;
                rows.Add(row);
            }
            return new AppStatus(slug, title, "ok", null, calls);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidCastException or FormatException or OverflowException)
        {
            _logger.LogWarning(ex, "AI usage: couldn't read {App}", slug);
            return new AppStatus(slug, title, "unreadable", "Its usage records couldn't be read.", 0);
        }
    }

    private static string? Trim(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        return s.Length > 120 ? s[..120] : s;
    }
}
