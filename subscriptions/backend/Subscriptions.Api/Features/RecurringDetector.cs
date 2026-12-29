namespace Subscriptions.Api.Features;

public sealed record Charge(DateTime Date, decimal Amount);

/// <summary>A run of charges that looks like a subscription.</summary>
public sealed record RecurringCandidate(
    string MerchantKey,
    string Name,
    string Category,
    string Currency,
    string Cadence,
    decimal Amount,
    bool AmountVaries,
    IReadOnlyList<Charge> Charges,
    DateTime NextExpected);

/// <summary>
/// Finds recurring charges in a statement. Deterministic by design: what is or
/// isn't a subscription is decided by dates and amounts, never by a model.
///
/// Charges are grouped by merchant key and currency, then each group's gaps
/// are matched against a cadence with enough slack for weekends, bank
/// holidays and short months (a charge on the 31st lands on the 28th in
/// February). Yearly needs two charges; everything else three, because two
/// charges a month apart are just as often two unrelated purchases.
/// </summary>
public static class RecurringDetector
{
    public sealed record Cadence(string Name, int MinDays, int MaxDays, int MinCharges);

    public static readonly Cadence[] Cadences =
    {
        new("weekly", 5, 9, 3),
        new("fortnightly", 12, 17, 3),
        new("monthly", 26, 35, 3),
        new("quarterly", 83, 99, 3),
        new("yearly", 350, 380, 2),
    };

    /// <summary>Within this share of the typical amount counts as "the same price".</summary>
    public const decimal AmountTolerance = 0.10m;

    public static List<RecurringCandidate> Detect(IEnumerable<StatementTransaction> transactions)
    {
        var results = new List<RecurringCandidate>();
        var groups = transactions
            .Where(t => t.IsSpending && t.Amount > 0)
            .GroupBy(t => (Key: MerchantNormalizer.Key(t.Description), t.Currency))
            .Where(g => g.Key.Key.Length > 0);

        foreach (var g in groups)
        {
            var charges = g.Select(t => new Charge(t.Date.Date, t.Amount))
                .Distinct()
                .OrderBy(c => c.Date).ToList();

            var whole = Classify(charges);
            if (whole != null && !Varies(charges))
            {
                results.Add(Build(g.Key.Key, g.Key.Currency, whole, charges, false));
                continue;
            }

            // The same merchant can bill two plans (iCloud and Apple Music
            // both from APPLE.COM/BILL): try each price on its own.
            var clusters = ClusterByAmount(charges).Select(c => (Charges: c, Cadence: Classify(c))).Where(x => x.Cadence != null).ToList();
            if (clusters.Count > 0)
            {
                foreach (var (c, cadence) in clusters)
                {
                    var key = clusters.Count > 1 ? $"{g.Key.Key} {Median(c.Select(x => x.Amount)):0.00}" : g.Key.Key;
                    results.Add(Build(key, g.Key.Currency, cadence!, c, Varies(c)));
                }
                continue;
            }
            if (whole != null) results.Add(Build(g.Key.Key, g.Key.Currency, whole, charges, true));
        }
        return results.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static RecurringCandidate Build(string key, string currency, Cadence cadence, List<Charge> charges, bool varies)
    {
        var baseKey = key.Contains(' ') && decimal.TryParse(key[(key.LastIndexOf(' ') + 1)..], out _) ? key[..key.LastIndexOf(' ')] : key;
        return new RecurringCandidate(key, MerchantNormalizer.DisplayName(baseKey), MerchantNormalizer.GuessCategory(baseKey), currency,
            cadence.Name, charges[^1].Amount, varies, charges, NextAfter(charges.Select(c => c.Date).ToList(), cadence.Name));
    }

    /// <summary>The cadence these dated charges follow, or null.</summary>
    public static Cadence? Classify(IReadOnlyList<Charge> charges)
    {
        var dates = charges.Select(c => c.Date.Date).Distinct().OrderBy(d => d).ToList();
        if (dates.Count < 2) return null;
        var gaps = new List<int>();
        for (var i = 1; i < dates.Count; i++) gaps.Add((dates[i] - dates[i - 1]).Days);
        var median = gaps.OrderBy(x => x).ElementAt(gaps.Count / 2);
        foreach (var c in Cadences)
        {
            if (dates.Count < c.MinCharges) continue;
            if (median < c.MinDays || median > c.MaxDays) continue;
            var fit = gaps.Count(d => d >= c.MinDays && d <= c.MaxDays);
            if (fit >= Math.Ceiling(gaps.Count * 0.8)) return c;
        }
        return null;
    }

    /// <summary>
    /// "Amount changes": the price moved by more than 10% more than once. A
    /// single step (15.99 → 17.99) is a price change, flagged separately as a
    /// rise; a bill that goes 120 → 180 → 95 genuinely varies.
    /// </summary>
    public static bool Varies(IReadOnlyList<Charge> charges)
    {
        var ordered = charges.OrderBy(c => c.Date).ToList();
        var changes = 0;
        for (var i = 1; i < ordered.Count; i++)
            if (Math.Abs(ordered[i].Amount - ordered[i - 1].Amount) > ordered[i - 1].Amount * AmountTolerance) changes++;
        return changes >= 2;
    }

    private static decimal Median(IEnumerable<decimal> values)
    {
        var v = values.OrderBy(x => x).ToList();
        return v.Count == 0 ? 0 : v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
    }

    private static List<List<Charge>> ClusterByAmount(List<Charge> charges)
    {
        var clusters = new List<List<Charge>>();
        foreach (var c in charges.OrderBy(c => c.Amount))
        {
            var last = clusters.LastOrDefault();
            if (last != null && c.Amount <= last[0].Amount * (1 + AmountTolerance)) last.Add(c);
            else clusters.Add(new List<Charge> { c });
        }
        return clusters.Select(c => c.OrderBy(x => x.Date).ToList()).ToList();
    }

    /// <summary>
    /// The next charge after the last one. Monthly and quarterly keep the
    /// usual day of the month (the 31st stays the 31st, or the month's last
    /// day), so one short month doesn't drift every later estimate.
    /// </summary>
    public static DateTime NextAfter(IReadOnlyList<DateTime> dates, string cadence)
    {
        var last = dates.Max().Date;
        switch (cadence)
        {
            case "weekly": return last.AddDays(7);
            case "fortnightly": return last.AddDays(14);
            case "yearly": return last.AddYears(1);
            case "monthly":
            case "quarterly":
                var anchor = dates.Select(d => d.Day).OrderBy(d => d).ElementAt(dates.Count / 2);
                if (dates.Any(d => d.Day == DateTime.DaysInMonth(d.Year, d.Month) && d.Day < anchor)) anchor = Math.Max(anchor, dates.Max(d => d.Day));
                // A charge a few days into the month after its usual day (the 31st
                // paid on the 2nd) still belongs to the month before.
                var month = new DateTime(last.Year, last.Month, 1);
                var prev = month.AddMonths(-1);
                var prevAnchor = new DateTime(prev.Year, prev.Month, Math.Min(anchor, DateTime.DaysInMonth(prev.Year, prev.Month)));
                if (last.Day < anchor && (last - prevAnchor).Days <= 5) month = prev;
                var next = month.AddMonths(cadence == "monthly" ? 1 : 3);
                return new DateTime(next.Year, next.Month, Math.Min(anchor, DateTime.DaysInMonth(next.Year, next.Month)));
            default: return last.AddMonths(1);
        }
    }
}
