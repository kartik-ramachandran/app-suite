using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TaxPack.Api.Data;

namespace TaxPack.Api.Features;

/// <summary>How one source fared: read, or why not.</summary>
/// <param name="State">ok | not-set-up (that app has no data yet) | not-shared (only Atrium's local owner sees other apps)</param>
public sealed record SourceStatus(string Source, string App, string AppTitle, string State, string? Note);

/// <summary>
/// Gathers the spending records for a tax pack:
///   • receipts and bills from Money Manager (money-manager/app.db: "Receipts", "Bills"),
///   • subscription charges from Subscriptions (subscriptions/app.db: "SubscriptionCharges" joined to "Subscriptions"),
///   • items entered in this app ("TaxPackManualItems").
/// Other apps' databases are opened read-only (<see cref="SiblingDb"/>) and
/// only their local owner's rows are read, and only for this app's own local
/// owner: under Atrium that is the same person. Anyone else sees only what
/// they entered here. A missing database, table or column is "not set up".
/// </summary>
public sealed class TaxPackSources
{
    public const string MoneyApp = "money-manager";
    public const string SubscriptionsApp = "subscriptions";

    private readonly IConfiguration _config;
    private readonly AppDbContext _db;
    private readonly ILogger<TaxPackSources> _logger;

    public TaxPackSources(IConfiguration config, AppDbContext db, ILogger<TaxPackSources> logger)
    { _config = config; _db = db; _logger = logger; }

    public sealed record Gathered(List<SourceItem> Items, List<SourceStatus> Statuses);

    private sealed class ManualRow
    {
        public int Id { get; set; }
        public string Date { get; set; } = "";
        public string Merchant { get; set; } = "";
        public double Amount { get; set; }
        public string? Currency { get; set; }
        public string? Category { get; set; }
    }

    /// <summary>True when this user is the app's local-mode owner, who may see the other Atrium apps' records.</summary>
    public async Task<bool> SharesOtherAppsAsync(string userId, CancellationToken ct)
    {
        if (!Middleware.LocalMode.IsEnabled(_config)) return false;
        return await _db.Users.AnyAsync(u => u.Id == userId && u.Email == Middleware.LocalMode.OwnerEmail, ct);
    }

    public async Task<Gathered> GatherAsync(string userId, CancellationToken ct)
    {
        var items = new List<SourceItem>();
        var statuses = new List<SourceStatus>();
        var shared = await SharesOtherAppsAsync(userId, ct);

        if (!shared)
        {
            const string note = "Records from other Atrium apps are only included when this app runs in Atrium (local mode).";
            statuses.Add(new SourceStatus("receipt", MoneyApp, "Money Manager", "not-shared", note));
            statuses.Add(new SourceStatus("bill", MoneyApp, "Money Manager", "not-shared", note));
            statuses.Add(new SourceStatus("subscription", SubscriptionsApp, "Subscriptions", "not-shared", note));
        }
        else
        {
            ReadMoneyManager(items, statuses);
            ReadSubscriptions(items, statuses);
        }

        var manual = await _db.Database.SqlQuery<ManualRow>($@"
            SELECT ""Id"", ""Date"", ""Merchant"", ""Amount"", ""Currency"", ""Category"" FROM ""TaxPackManualItems"" WHERE ""UserId""={userId}").ToListAsync(ct);
        items.AddRange(manual.Where(m => m.Amount > 0 && Day(m.Date) != null)
            .Select(m => new SourceItem("manual", m.Id, Day(m.Date)!.Value, m.Merchant, Math.Round((decimal)m.Amount, 2), Currency.Normalise(m.Currency), m.Category)));
        statuses.Add(new SourceStatus("manual", "tax-pack", "Tax Pack", "ok", null));
        return new Gathered(items, statuses);
    }

    private void ReadMoneyManager(List<SourceItem> items, List<SourceStatus> statuses)
    {
        using var db = SiblingDb.Open(_config, MoneyApp);
        string? owner = db?.OwnerId();
        foreach (var (source, table, nameCol, dateCol, amountCol, fallback) in new[]
        {
            ("receipt", "Receipts", "Merchant", "PurchaseDate", "Total", "Receipt"),
            ("bill", "Bills", "Biller", "DueDate", "Amount", "Bill"),
        })
        {
            if (db == null || owner == null || !db.HasColumns(table, "Id", "UserId", nameCol, dateCol, amountCol, "Currency", "Category"))
            {
                statuses.Add(new SourceStatus(source, MoneyApp, "Money Manager", "not-set-up",
                    $"Money Manager has no {table.ToLowerInvariant()} yet, so none are included."));
                continue;
            }
            try
            {
                using var cmd = db.Command($@"SELECT ""Id"", ""{nameCol}"", ""{dateCol}"", ""Currency"", ""{amountCol}"", ""Category"" FROM ""{table}"" WHERE CAST(""UserId"" AS TEXT) = $owner",
                    ("$owner", owner));
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var amount = r.IsDBNull(4) ? 0 : Convert.ToDouble(r.GetValue(4), CultureInfo.InvariantCulture);
                    var date = Day(r.IsDBNull(2) ? null : Convert.ToString(r.GetValue(2), CultureInfo.InvariantCulture));
                    if (amount <= 0 || date == null) continue;
                    var name = r.IsDBNull(1) ? null : r.GetString(1);
                    items.Add(new SourceItem(source, r.GetInt32(0), date.Value, string.IsNullOrWhiteSpace(name) ? fallback : name.Trim(),
                        Math.Round((decimal)amount, 2), Currency.Normalise(r.IsDBNull(3) ? null : r.GetString(3)), r.IsDBNull(5) ? null : r.GetString(5)));
                }
                statuses.Add(new SourceStatus(source, MoneyApp, "Money Manager", "ok", null));
            }
            catch (SqliteException ex)
            {
                _logger.LogWarning(ex, "Tax pack: could not read {Table} from Money Manager", table);
                statuses.Add(new SourceStatus(source, MoneyApp, "Money Manager", "not-set-up", $"Money Manager's {table.ToLowerInvariant()} couldn't be read."));
            }
        }
    }

    private void ReadSubscriptions(List<SourceItem> items, List<SourceStatus> statuses)
    {
        using var db = SiblingDb.Open(_config, SubscriptionsApp);
        var owner = db?.OwnerId();
        if (db == null || owner == null
            || !db.HasColumns("SubscriptionCharges", "Id", "UserId", "SubscriptionId", "ChargeDate", "Amount", "Currency")
            || !db.HasColumns("Subscriptions", "Id", "UserId", "Name", "Category"))
        {
            statuses.Add(new SourceStatus("subscription", SubscriptionsApp, "Subscriptions", "not-set-up", "Subscriptions has no charges yet, so none are included."));
            return;
        }
        try
        {
            using var cmd = db.Command(@"
                SELECT c.""Id"", s.""Name"", c.""ChargeDate"", c.""Currency"", c.""Amount"", s.""Category""
                FROM ""SubscriptionCharges"" c JOIN ""Subscriptions"" s ON s.""Id"" = c.""SubscriptionId"" AND s.""UserId"" = c.""UserId""
                WHERE CAST(c.""UserId"" AS TEXT) = $owner", ("$owner", owner));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var amount = r.IsDBNull(4) ? 0 : Convert.ToDouble(r.GetValue(4), CultureInfo.InvariantCulture);
                var date = Day(r.IsDBNull(2) ? null : r.GetString(2));
                if (amount <= 0 || date == null) continue;
                items.Add(new SourceItem("subscription", r.GetInt32(0), date.Value, r.IsDBNull(1) ? "Subscription" : r.GetString(1),
                    Math.Round((decimal)amount, 2), Currency.Normalise(r.IsDBNull(3) ? null : r.GetString(3)), r.IsDBNull(5) ? null : r.GetString(5)));
            }
            statuses.Add(new SourceStatus("subscription", SubscriptionsApp, "Subscriptions", "ok", null));
        }
        catch (SqliteException ex)
        {
            _logger.LogWarning(ex, "Tax pack: could not read Subscriptions");
            statuses.Add(new SourceStatus("subscription", SubscriptionsApp, "Subscriptions", "not-set-up", "Subscriptions' charges couldn't be read."));
        }
    }

    /// <summary>A yyyy-MM-dd (or longer ISO) date, or null.</summary>
    public static DateTime? Day(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        if (DateTime.TryParseExact(t[..Math.Min(10, t.Length)], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        return DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d.Date : null;
    }
}
