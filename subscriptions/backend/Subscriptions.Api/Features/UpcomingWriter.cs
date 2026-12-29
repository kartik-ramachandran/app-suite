using Microsoft.EntityFrameworkCore;
using Subscriptions.Api.Data;

namespace Subscriptions.Api.Features;

/// <summary>
/// Atrium's shared contract for dated items: the AtriumUpcoming table in this
/// app's own database, which other apps (Today) read read-only. Each active
/// subscription has its next expected charge, and a yearly one also a heads-up
/// 14 days before the renewal (the window in which cancelling still saves
/// money). Rows are rewritten whenever the subscription changes, and all of
/// them on every start. Dates already past are left out: a late charge is not
/// something owed, and the page flags it as "missing" instead.
/// </summary>
public static class UpcomingWriter
{
    public const string Source = "subscriptions";
    public const int RenewalNoticeDays = 14;

    public const string TableSql = @"CREATE TABLE IF NOT EXISTS ""AtriumUpcoming"" (""Id"" INTEGER PRIMARY KEY, ""Source"" TEXT, ""ItemId"" TEXT, ""Title"" TEXT, ""Detail"" TEXT NULL, ""Date"" TEXT, ""Route"" TEXT, ""UpdatedAt"" TEXT)";

    public sealed record Entry(string ItemId, string Title, string Detail, DateTime Date);

    private sealed class Row
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Cadence { get; set; } = "monthly";
        public double? Amount { get; set; }
        public string? Currency { get; set; }
        public string Status { get; set; } = "active";
        public string? NextExpected { get; set; }
    }

    /// <summary>What a subscription puts on the shared list today. Pure, so it is unit-tested.</summary>
    public static List<Entry> EntriesFor(int id, string name, string status, string cadence, decimal amount, string? currency, DateTime? next, DateTime today)
    {
        var list = new List<Entry>();
        if (status != "active" || next is not DateTime due) return list;
        var price = $"{currency} {amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}".Trim();
        if (due.Date >= today.Date)
            list.Add(new Entry($"{id}", name, $"{price} · {cadence} charge", due.Date));
        if (cadence == "yearly")
        {
            var notice = due.Date.AddDays(-RenewalNoticeDays);
            if (notice >= today.Date)
                list.Add(new Entry($"{id}:renewal", $"{name} renews in {RenewalNoticeDays} days",
                    $"{price} · annual renewal on {due.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}", notice));
        }
        return list;
    }

    public static async Task ClearAsync(AppDbContext db, int id, CancellationToken ct = default)
    {
        var item = $"{id}";
        var renewal = $"{id}:renewal";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $@"DELETE FROM ""AtriumUpcoming"" WHERE ""Source""={Source} AND (""ItemId""={item} OR ""ItemId""={renewal})", ct);
    }

    /// <summary>Rewrite the rows of one subscription (any user's: ids are unique).</summary>
    public static async Task SyncAsync(AppDbContext db, int id, CancellationToken ct = default)
    {
        var rows = await db.Database.SqlQuery<Row>(
            $@"SELECT ""Id"", ""Name"", ""Cadence"", ""Amount"", ""Currency"", ""Status"", ""NextExpected"" FROM ""Subscriptions"" WHERE ""Id""={id}").ToListAsync(ct);
        await ClearAsync(db, id, ct);
        foreach (var r in rows) await WriteAsync(db, r, ct);
    }

    public static async Task SyncAllAsync(AppDbContext db, CancellationToken ct = default)
    {
        var rows = await db.Database.SqlQuery<Row>(
            $@"SELECT ""Id"", ""Name"", ""Cadence"", ""Amount"", ""Currency"", ""Status"", ""NextExpected"" FROM ""Subscriptions""").ToListAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""AtriumUpcoming"" WHERE ""Source""={Source}", ct);
        foreach (var r in rows) await WriteAsync(db, r, ct);
    }

    private static async Task WriteAsync(AppDbContext db, Row r, CancellationToken ct)
    {
        var now = DateTime.UtcNow.ToString("o");
        foreach (var e in EntriesFor(r.Id, r.Name, r.Status, r.Cadence, (decimal)(r.Amount ?? 0), r.Currency, SubscriptionStore.ParseDay(r.NextExpected), DateTime.UtcNow.Date))
        {
            var day = SubscriptionStore.Day(e.Date);
            await db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO ""AtriumUpcoming"" (""Source"", ""ItemId"", ""Title"", ""Detail"", ""Date"", ""Route"", ""UpdatedAt"")
                VALUES ({Source}, {e.ItemId}, {e.Title}, {e.Detail}, {day}, {"/"}, {now})", ct);
        }
    }
}
