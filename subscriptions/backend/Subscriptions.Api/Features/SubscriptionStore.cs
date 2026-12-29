using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Subscriptions.Api.Data;

namespace Subscriptions.Api.Features;

/// <summary>
/// The "Subscriptions" and "SubscriptionCharges" tables (raw SQL, created by
/// <see cref="AppSchema"/>). Every query is scoped to one user.
/// Only the subscriptions a user chose to keep, and their charge dates and
/// amounts, are ever written; never the statement itself.
/// </summary>
public sealed class SubscriptionStore
{
    private readonly AppDbContext _db;
    public SubscriptionStore(AppDbContext db) => _db = db;

    public sealed class SubRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string? MerchantKey { get; set; }
        public string? Category { get; set; }
        public string Cadence { get; set; } = "monthly";
        public double? Amount { get; set; }
        public string? Currency { get; set; }
        public string Status { get; set; } = "active";
        public string? FirstSeen { get; set; }
        public string? LastSeen { get; set; }
        public string? NextExpected { get; set; }
        public int AmountVaries { get; set; }
        public string? ReviewedAt { get; set; }
        public string? RemindAfter { get; set; }
        public string? ReviewDecision { get; set; }
        public string? Notes { get; set; }
        public string? CreatedAt { get; set; }
    }

    public sealed class ChargeRow
    {
        public int Id { get; set; }
        public int SubscriptionId { get; set; }
        public string ChargeDate { get; set; } = "";
        public double Amount { get; set; }
        public string? Currency { get; set; }
    }

    public const string Columns = @"""Id"", ""Name"", ""MerchantKey"", ""Category"", ""Cadence"", ""Amount"", ""Currency"", ""Status"", ""FirstSeen"", ""LastSeen"", ""NextExpected"", ""AmountVaries"", ""ReviewedAt"", ""RemindAfter"", ""ReviewDecision"", ""Notes"", ""CreatedAt""";

    public static string Day(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateTime? ParseDay(string? s) =>
        DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public Task<List<SubRow>> ListAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQueryRaw<SubRow>(
            $@"SELECT {Columns} FROM ""Subscriptions"" WHERE ""UserId"" = {{0}} ORDER BY ""Name""", userId).ToListAsync(ct);

    public async Task<SubRow?> GetAsync(string userId, int id, CancellationToken ct = default) =>
        (await _db.Database.SqlQueryRaw<SubRow>(
            $@"SELECT {Columns} FROM ""Subscriptions"" WHERE ""UserId"" = {{0}} AND ""Id"" = {{1}}", userId, id).ToListAsync(ct)).FirstOrDefault();

    public Task<List<ChargeRow>> ChargesAsync(string userId, int? subscriptionId = null, CancellationToken ct = default) =>
        subscriptionId is int sid
            ? _db.Database.SqlQuery<ChargeRow>($@"SELECT ""Id"", ""SubscriptionId"", ""ChargeDate"", ""Amount"", ""Currency"" FROM ""SubscriptionCharges"" WHERE ""UserId""={userId} AND ""SubscriptionId""={sid} ORDER BY ""ChargeDate""").ToListAsync(ct)
            : _db.Database.SqlQuery<ChargeRow>($@"SELECT ""Id"", ""SubscriptionId"", ""ChargeDate"", ""Amount"", ""Currency"" FROM ""SubscriptionCharges"" WHERE ""UserId""={userId} ORDER BY ""ChargeDate""").ToListAsync(ct);

    public async Task<int> CreateAsync(string userId, string name, string? merchantKey, string category, string cadence, decimal amount, string currency,
        string? nextExpected, string? notes, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow.ToString("o");
        var ids = await _db.Database.SqlQuery<int>($@"
            INSERT INTO ""Subscriptions"" (""UserId"", ""Name"", ""MerchantKey"", ""Category"", ""Cadence"", ""Amount"", ""Currency"", ""Status"", ""NextExpected"", ""AmountVaries"", ""Notes"", ""CreatedAt"", ""UpdatedAt"")
            VALUES ({userId}, {name}, {merchantKey}, {category}, {cadence}, {(double)amount}, {currency}, {"active"}, {nextExpected}, {0}, {notes}, {now}, {now})
            RETURNING ""Id"" AS ""Value""").ToListAsync(ct);
        return ids.First();
    }

    /// <summary>Add charges not already recorded (same day, same amount), then refresh the subscription's dates and price.</summary>
    public async Task<int> MergeChargesAsync(string userId, int subscriptionId, IEnumerable<Charge> charges, string currency, CancellationToken ct = default)
    {
        var added = 0;
        var now = DateTime.UtcNow.ToString("o");
        foreach (var c in charges)
        {
            var day = Day(c.Date);
            var amount = (double)Math.Round(c.Amount, 2);
            added += await _db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO ""SubscriptionCharges"" (""UserId"", ""SubscriptionId"", ""ChargeDate"", ""Amount"", ""Currency"", ""CreatedAt"")
                SELECT {userId}, {subscriptionId}, {day}, {amount}, {currency}, {now}
                WHERE NOT EXISTS (SELECT 1 FROM ""SubscriptionCharges"" WHERE ""UserId""={userId} AND ""SubscriptionId""={subscriptionId}
                                  AND ""ChargeDate""={day} AND ABS(""Amount"" - {amount}) < 0.005)", ct);
        }
        await RefreshAsync(userId, subscriptionId, ct);
        return added;
    }

    /// <summary>Recompute first/last seen, latest price, "amount changes" and the next expected charge from the stored history.</summary>
    public async Task RefreshAsync(string userId, int subscriptionId, CancellationToken ct = default)
    {
        var sub = await GetAsync(userId, subscriptionId, ct);
        if (sub == null) return;
        var history = (await ChargesAsync(userId, subscriptionId, ct))
            .Select(c => (Date: ParseDay(c.ChargeDate), c.Amount)).Where(c => c.Date != null)
            .Select(c => new Charge(c.Date!.Value, (decimal)c.Amount)).OrderBy(c => c.Date).ToList();
        if (history.Count == 0) return;
        var next = sub.Status == "active" ? Day(RecurringDetector.NextAfter(history.Select(h => h.Date).ToList(), sub.Cadence)) : null;
        var varies = RecurringDetector.Varies(history) ? 1 : 0;
        var now = DateTime.UtcNow.ToString("o");
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""Subscriptions"" SET ""FirstSeen""={Day(history[0].Date)}, ""LastSeen""={Day(history[^1].Date)},
                ""Amount""={(double)history[^1].Amount}, ""AmountVaries""={varies}, ""NextExpected""={next}, ""UpdatedAt""={now}
            WHERE ""Id""={subscriptionId} AND ""UserId""={userId}", ct);
    }

    public async Task<bool> DeleteAsync(string userId, int id, CancellationToken ct = default)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""Subscriptions"" WHERE ""Id""={id} AND ""UserId""={userId}", ct);
        if (n > 0)
        {
            await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""SubscriptionCharges"" WHERE ""SubscriptionId""={id} AND ""UserId""={userId}", ct);
            await UpcomingWriter.ClearAsync(_db, id, ct);
        }
        return n > 0;
    }
}
