using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Cosmos.Api.Services;

/// <summary>
/// Reads what people have saved in the OTHER Atrium apps, so Cosmos can show
/// all of it as one linked graph. Under Atrium every app keeps its own SQLite
/// database at &lt;data root&gt;/app-data/&lt;app&gt;/app.db; this app's own folder is
/// APP_DATA_DIR, so its parent holds them all.
///
/// Safety: databases are opened read-only and never written. Account and
/// system tables are skipped, and so is any column whose name suggests a
/// secret (password, token, key, hash…), or whose value looks like one.
/// </summary>
public class AtriumAppsSource
{
    public record Item(string App, string Table, string Id, string Title, string Content);

    private const int MaxRowsPerTable = 300;
    private const int MaxFieldChars = 2500;
    private const int MaxContentChars = 8000;

    private static readonly HashSet<string> SkipTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "Users", "Teams", "TeamMembers", "ModuleJobs", "PromptApprovals", "KnowledgeNodes", "KnowledgeLinks",
        "Notifications", "ApiKeys", "PdfApiKeys", "RefreshTokens", "Organizations", "OrganizationMembers",
        "Invitations", "OrgInvitations", "Referrals", "UsageRecords", "ApiUsage", "AuditLogs", "AuditLog",
        "WebhookSubscriptions", "Webhooks", "WebhookDeliveries", "McpConnections", "McpServers", "UserSecrets",
        "UserAiSettings", "PasswordResetTokens", "CalendarConnections", "MeetingBotConfigs", "PromptTraces", "AppUsages",
        "FileAttachments", "PromptTests", "Memberships", "Subscriptions", "Payments", "LoginAttempts",
    };
    private static readonly Regex CacheTable = new("catalog|cache|snapshot|lookup|registry|seed", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SecretName = new(
        "key$|pass(word)?|token|secret|api_?key|apikey|privatekey|private_key|hash|salt|credential|otp|pin$|signature|cookie|session(id|key)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SkipColumn = new(
        "^(id|userid|teamid|organizationid|orgid|ownerid|createdat|updatedat|deletedat|isdeleted|isactive|version|rowversion|sortorder|position)$|(path|filename|url|uri|mime|contenttype|bytes|size|width|height|duration|hash)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LooksSecret = new(
        @"^(sk-|pk_|rk_|ghp_|gho_|xox[bap]-|AKIA|eyJ[A-Za-z0-9_-]{10,}\.)|-----BEGIN [A-Z ]*PRIVATE KEY",
        RegexOptions.Compiled);
    private static readonly string[] TitleColumns =
    {
        "Title", "Name", "Nickname", "SourceLabel", "Subject", "Merchant", "Biller", "Product", "Destination",
        "Question", "Topic", "Label", "Occasion", "Headline", "Company", "FullName", "Event", "Item",
    };
    private static readonly string[] OrderColumns = { "UpdatedAt", "CreatedAt", "Date" };

    private readonly ILogger<AtriumAppsSource> _logger;
    public AtriumAppsSource(ILogger<AtriumAppsSource> logger) => _logger = logger;

    /// <summary>Folder holding every app's data folder, or null when this app isn't run by Atrium.</summary>
    public static string? DataRoot()
    {
        var own = Environment.GetEnvironmentVariable("APP_DATA_DIR");
        if (string.IsNullOrWhiteSpace(own)) return null;
        return Directory.GetParent(Path.GetFullPath(own).TrimEnd('\\', '/'))?.FullName;
    }

    public static string? OwnSlug()
    {
        var own = Environment.GetEnvironmentVariable("APP_DATA_DIR");
        return string.IsNullOrWhiteSpace(own) ? null : Path.GetFileName(Path.GetFullPath(own).TrimEnd('\\', '/'));
    }

    public List<Item> ReadAll()
    {
        var items = new List<Item>();
        var root = DataRoot();
        if (root is null || !Directory.Exists(root)) return items;
        var self = OwnSlug();
        foreach (var dir in Directory.GetDirectories(root))
        {
            var slug = Path.GetFileName(dir);
            if (string.Equals(slug, self, StringComparison.OrdinalIgnoreCase)) continue;
            var db = Path.Combine(dir, "app.db");
            if (!File.Exists(db) || new FileInfo(db).Length == 0) continue;
            try { items.AddRange(ReadApp(slug, db)); }
            catch (Exception ex) { _logger.LogWarning(ex, "Cosmos: couldn't read {App}", slug); }
        }
        return items;
    }

    private IEnumerable<Item> ReadApp(string slug, string dbPath)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = false }.ToString();
        using var conn = new SqliteConnection(cs);
        conn.Open();

        // In local mode each app has one owner account; only their rows are read.
        string? owner = null;
        try
        {
            using var c = conn.CreateCommand();
            c.CommandText = "SELECT CAST(Id AS TEXT) FROM Users WHERE Email = 'owner@local.invalid' LIMIT 1";
            owner = c.ExecuteScalar() as string;
        }
        catch { /* no Users table */ }

        var tables = new List<string>();
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' AND name NOT LIKE '\\_\\_%' ESCAPE '\\'";
            using var r = c.ExecuteReader();
            while (r.Read()) tables.Add(r.GetString(0));
        }

        var items = new List<Item>();
        foreach (var table in tables)
        {
            // Downloaded lists and caches aren't things you saved.
            if (SkipTables.Contains(table) || SecretName.IsMatch(table) || CacheTable.IsMatch(table)) continue;
            try { items.AddRange(ReadTable(conn, slug, table, owner)); }
            catch (Exception ex) { _logger.LogDebug(ex, "Cosmos: skipped {App}.{Table}", slug, table); }
        }
        return items;
    }

    private static IEnumerable<Item> ReadTable(SqliteConnection conn, string slug, string table, string? owner)
    {
        var cols = new List<(string Name, string Type)>();
        using (var c = conn.CreateCommand())
        {
            c.CommandText = $"PRAGMA table_info(\"{table.Replace("\"", "\"\"")}\")";
            using var r = c.ExecuteReader();
            while (r.Read()) cols.Add((r.GetString(1), r.IsDBNull(2) ? "" : r.GetString(2)));
        }
        var names = cols.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains("Id")) yield break;

        var title = TitleColumns.FirstOrDefault(names.Contains);
        var textCols = cols
            .Where(c => !SkipColumn.IsMatch(c.Name) && !SecretName.IsMatch(c.Name) && !c.Name.EndsWith("Id", StringComparison.Ordinal))
            .Where(c => c.Type.Length == 0 || c.Type.Contains("TEXT", StringComparison.OrdinalIgnoreCase) || c.Type.Contains("CHAR", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Name)
            .Where(n => !string.Equals(n, title, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (title is null && textCols.Count == 0) yield break;

        var q = (string n) => $"\"{n.Replace("\"", "\"\"")}\"";
        var select = new List<string> { $"CAST({q("Id")} AS TEXT)" , title is null ? "NULL" : $"CAST({q(title)} AS TEXT)" };
        select.AddRange(textCols.Select(n => $"CAST({q(n)} AS TEXT)"));
        var where = owner is not null && names.Contains("UserId") ? $" WHERE CAST({q("UserId")} AS TEXT) = $owner" : "";
        var order = OrderColumns.FirstOrDefault(names.Contains) is { } oc ? $" ORDER BY {q(oc)} DESC" : "";

        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {string.Join(", ", select)} FROM {q(table)}{where}{order} LIMIT {MaxRowsPerTable}";
        if (where.Length > 0) cmd.Parameters.AddWithValue("$owner", owner);
        using var rows = cmd.ExecuteReader();
        while (rows.Read())
        {
            var id = rows.IsDBNull(0) ? null : rows.GetString(0);
            if (string.IsNullOrEmpty(id)) continue;
            var t = rows.IsDBNull(1) ? null : Clean(rows.GetString(1), 200);
            var body = new StringBuilder();
            for (var i = 0; i < textCols.Count; i++)
            {
                if (rows.IsDBNull(i + 2)) continue;
                var text = Readable(rows.GetString(i + 2));
                if (string.IsNullOrWhiteSpace(text)) continue;
                body.Append(Humanize(textCols[i])).Append(": ").Append(text).Append("\n\n");
                if (body.Length > MaxContentChars) break;
            }
            var content = body.Length > MaxContentChars ? body.ToString(0, MaxContentChars) + "…" : body.ToString().Trim();
            if (string.IsNullOrWhiteSpace(t) && string.IsNullOrWhiteSpace(content)) continue;
            yield return new Item(slug, table, id, string.IsNullOrWhiteSpace(t) ? $"{Humanize(table)} {id[..Math.Min(8, id.Length)]}" : t!, content);
        }
    }

    /// <summary>Plain text from a column: JSON is flattened to its words, blobs and secrets are dropped.</summary>
    private static string Readable(string value)
    {
        value = value.Trim();
        if (value.Length == 0 || value is "[]" or "{}" or "null") return "";
        if (LooksSecret.IsMatch(value)) return "";
        if ((value[0] == '{' || value[0] == '[') && value.Length > 1)
        {
            try
            {
                using var doc = JsonDocument.Parse(value);
                var sb = new StringBuilder();
                Flatten(doc.RootElement, sb, null);
                return Clean(sb.ToString(), MaxFieldChars) ?? "";
            }
            catch { /* not JSON after all */ }
        }
        // Long runs with no spaces are encoded data (images, keys), not writing.
        if (value.Length > 120 && !value.Contains(' ')) return "";
        return Clean(value, MaxFieldChars) ?? "";
    }

    private static void Flatten(JsonElement e, StringBuilder sb, string? key)
    {
        if (sb.Length > MaxFieldChars) return;
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                    if (!SecretName.IsMatch(p.Name) && !SkipColumn.IsMatch(p.Name)) Flatten(p.Value, sb, p.Name);
                break;
            case JsonValueKind.Array:
                foreach (var x in e.EnumerateArray()) Flatten(x, sb, key);
                break;
            case JsonValueKind.String:
                var s = e.GetString();
                if (!string.IsNullOrWhiteSpace(s) && !LooksSecret.IsMatch(s) && !(s.Length > 120 && !s.Contains(' ')))
                    sb.Append(s.Trim()).Append(s.TrimEnd().EndsWith('.') ? " " : ". ");
                break;
        }
    }

    // Secret-shaped strings inside ordinary text (a pasted key or sign-in token).
    private static readonly Regex SecretInText = new(
        @"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{4,}\.[A-Za-z0-9_-]+|\b(sk|pk|rk)[-_][A-Za-z0-9_-]{16,}|\bgh[pousr]_[A-Za-z0-9]{20,}|\bxox[abpr]-[A-Za-z0-9-]{10,}|\bAKIA[0-9A-Z]{16}\b|-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(-----END [A-Z ]*PRIVATE KEY-----|$)|\b[A-Fa-f0-9]{40,}\b",
        RegexOptions.Compiled);

    private static string? Clean(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = SecretInText.Replace(s, "[hidden]");
        s = Regex.Replace(s.Trim(), @"[ \t]+", " ");
        return s.Length > max ? s[..max] + "…" : s;
    }

    private static string Humanize(string name) =>
        Regex.Replace(Regex.Replace(name, "Json$", ""), "(?<=[a-z])(?=[A-Z])", " ");
}
