namespace AiUsage.Api.Features;

/// <summary>One grouped slice of one app's usage table: a day, a feature, a provider and a model.</summary>
public sealed class UsageRow
{
    public string App { get; set; } = "";
    public string Day { get; set; } = "";
    public string? Feature { get; set; }
    public string? Provider { get; set; }
    public string? Model { get; set; }
    public int Calls { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public long TotalTokens { get; set; }
}

public sealed record UsageTotals(int Calls, long InputTokens, long OutputTokens, long TotalTokens, decimal CostUsd, int UnpricedCalls);
public sealed record UsageSlice(string Key, string? Label, int Calls, long InputTokens, long OutputTokens, long TotalTokens, decimal CostUsd);

/// <summary>Sums usage rows into the dashboard's breakdowns. Pure, so it is unit-tested directly.</summary>
public sealed class UsageAggregator
{
    private readonly IReadOnlyDictionary<string, ModelPrice> _own;
    public UsageAggregator(IReadOnlyDictionary<string, ModelPrice>? ownPrices = null) => _own = ownPrices ?? new Dictionary<string, ModelPrice>();

    public bool IsPriced(UsageRow r) => ModelPricing.Lookup(r.Model, r.Provider, _own) != null;

    public decimal Cost(UsageRow r) => ModelPricing.Estimate(ModelPricing.Lookup(r.Model, r.Provider, _own), r.TotalTokens, r.InputTokens, r.OutputTokens);

    public UsageTotals Totals(IReadOnlyCollection<UsageRow> rows) => new(
        rows.Sum(r => r.Calls), rows.Sum(r => r.InputTokens), rows.Sum(r => r.OutputTokens), rows.Sum(r => r.TotalTokens),
        Math.Round(rows.Sum(Cost), 4), rows.Where(r => r.TotalTokens > 0 && !IsPriced(r)).Sum(r => r.Calls));

    public List<UsageSlice> By(IEnumerable<UsageRow> rows, Func<UsageRow, string> key, Func<UsageRow, string?>? label = null) =>
        rows.GroupBy(key).Select(g => new UsageSlice(g.Key, label?.Invoke(g.First()), g.Sum(r => r.Calls), g.Sum(r => r.InputTokens),
                g.Sum(r => r.OutputTokens), g.Sum(r => r.TotalTokens), Math.Round(g.Sum(Cost), 4)))
            .OrderByDescending(s => s.TotalTokens).ThenBy(s => s.Key, StringComparer.Ordinal).ToList();

    /// <summary>Every day in the range, including days with no calls, oldest first.</summary>
    public List<UsageSlice> ByDay(IEnumerable<UsageRow> rows, DateTime from, DateTime to)
    {
        var map = By(rows, r => r.Day).ToDictionary(s => s.Key);
        var days = new List<UsageSlice>();
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
        {
            var k = d.ToString("yyyy-MM-dd");
            days.Add(map.TryGetValue(k, out var s) ? s : new UsageSlice(k, null, 0, 0, 0, 0, 0));
        }
        return days;
    }

    public static string ModelKey(UsageRow r) => $"{(string.IsNullOrEmpty(r.Provider) ? "unknown" : r.Provider)} · {(string.IsNullOrEmpty(r.Model) ? "default" : r.Model)}";
}
