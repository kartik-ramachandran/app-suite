namespace Subscriptions.Api.Features;

/// <summary>Costs and warning flags for subscriptions, computed at read time so they never go stale.</summary>
public static class SubscriptionMath
{
    public static readonly string[] CadenceNames = RecurringDetector.Cadences.Select(c => c.Name).ToArray();

    public static decimal Monthly(decimal amount, string cadence) => Math.Round(cadence switch
    {
        "weekly" => amount * 52m / 12m,
        "fortnightly" => amount * 26m / 12m,
        "quarterly" => amount / 3m,
        "yearly" => amount / 12m,
        _ => amount,
    }, 2);

    public static decimal Yearly(decimal amount, string cadence) => Math.Round(cadence switch
    {
        "weekly" => amount * 52m,
        "fortnightly" => amount * 26m,
        "quarterly" => amount * 4m,
        "yearly" => amount,
        _ => amount * 12m,
    }, 2);

    public const int ReviewEveryDays = 90;
    public const int MissingAfterDays = 7;
    public const decimal PriceRiseShare = 0.05m;

    public sealed record FlagInput(int Id, string Status, string Category, DateTime? NextExpected, DateTime? ReviewedAt, DateTime? RemindAfter, IReadOnlyList<Charge> Charges);

    /// <summary>
    /// The latest price is more than 5% above the one before it, and that rise
    /// happened in the last 90 days (so it stays visible for a few cycles
    /// rather than only until the next charge at the new price).
    /// </summary>
    public static bool PriceRoseRecently(IReadOnlyList<Charge> ordered, DateTime today)
    {
        if (ordered.Count < 2) return false;
        var last = ordered[^1].Amount;
        var k = ordered.Count - 1;
        while (k > 0 && Math.Abs(ordered[k - 1].Amount - last) <= last * 0.005m) k--;
        if (k == 0) return false;
        var before = ordered[k - 1].Amount;
        return before > 0 && last > before * (1 + PriceRiseShare) && (today - ordered[k].Date.Date).Days <= ReviewEveryDays;
    }

    /// <summary>
    /// price-up: the price rose more than 5% within the last 90 days.
    /// review: active and not looked at for 90 days (unless snoozed).
    /// missing: an expected charge is a week or more late — maybe already cancelled.
    /// duplicate: another active subscription in the same kind of service.
    /// </summary>
    public static List<string> Flags(FlagInput s, IReadOnlyList<FlagInput> all, DateTime today)
    {
        var flags = new List<string>();
        var ordered = s.Charges.OrderBy(c => c.Date).ToList();
        if (PriceRoseRecently(ordered, today)) flags.Add("price-up");
        if (s.Status != "active") return flags;
        var snoozed = s.RemindAfter != null && s.RemindAfter.Value.Date > today;
        if (!snoozed && (s.ReviewedAt == null || (today - s.ReviewedAt.Value.Date).Days >= ReviewEveryDays))
            flags.Add("review");
        if (s.NextExpected != null && (today - s.NextExpected.Value.Date).Days >= MissingAfterDays)
            flags.Add("missing");
        if (MerchantNormalizer.DuplicateProne.Contains(s.Category) && all.Any(o => o.Id != s.Id && o.Status == "active" && o.Category == s.Category))
            flags.Add("duplicate");
        return flags;
    }
}
