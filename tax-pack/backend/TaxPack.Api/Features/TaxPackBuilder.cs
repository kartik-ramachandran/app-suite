using System.Text.RegularExpressions;

namespace TaxPack.Api.Features;

/// <summary>One spending record: from another Atrium app (read-only), or entered here (manual).</summary>
public sealed record SourceItem(string Source, int SourceId, DateTime Date, string Merchant, decimal Amount, string Currency, string? SourceCategory);

public sealed record TaxCategory(string Name, bool Deductible);

public sealed record PackItem(string Source, int SourceId, string Date, string Merchant, decimal Amount, string Currency, string? SourceCategory, string Category, bool Deductible, bool Overridden);

public sealed record CategoryTotal(string Category, bool Deductible, int Count, decimal Total);

public sealed record CurrencyTotal(string Currency, int Count, decimal Total, decimal DeductibleTotal, IReadOnlyList<CategoryTotal> ByCategory);

public sealed record SourceCount(string Source, int Found, int Included);

public sealed record Pack(TaxYearRange Year, IReadOnlyList<SourceCount> Sources, int DuplicatesSkipped, IReadOnlyList<PackItem> Items, IReadOnlyList<CurrencyTotal> Totals);

/// <summary>
/// Turns a year's receipts, bills, subscription charges and manual items into one
/// categorised list with totals. Pure: the controller does the reading.
/// </summary>
public static class TaxPackBuilder
{
    public const string Other = "Other";

    /// <summary>Order sources are trusted in when the same spend shows up twice: a receipt is the most detailed record.</summary>
    public static readonly string[] Sources = { "receipt", "bill", "subscription", "manual" };

    public static readonly TaxCategory[] DefaultCategories =
    {
        new("Office & supplies", false), new("Software & subscriptions", false), new("Phone & internet", false),
        new("Utilities", false), new("Rent & housing", false), new("Insurance", false), new("Travel & transport", false),
        new("Vehicle & fuel", false), new("Meals & entertainment", false), new("Health & medical", false),
        new("Groceries & household", false), new("Shopping", false), new("Loans & finance", false), new(Other, false),
    };

    /// <summary>Each source's own categories, mapped to the default set. Users can change any of these.</summary>
    public static readonly IReadOnlyDictionary<string, string> DefaultMapping = new Dictionary<string, string>
    {
        ["receipt:groceries"] = "Groceries & household", ["receipt:dining"] = "Meals & entertainment", ["receipt:transport"] = "Travel & transport",
        ["receipt:fuel"] = "Vehicle & fuel", ["receipt:utilities"] = "Utilities", ["receipt:shopping"] = "Shopping",
        ["receipt:health"] = "Health & medical", ["receipt:entertainment"] = "Meals & entertainment", ["receipt:travel"] = "Travel & transport",
        ["receipt:office"] = "Office & supplies", ["receipt:other"] = Other,
        ["bill:utilities"] = "Utilities", ["bill:internet"] = "Phone & internet", ["bill:phone"] = "Phone & internet",
        ["bill:insurance"] = "Insurance", ["bill:rent"] = "Rent & housing", ["bill:subscription"] = "Software & subscriptions",
        ["bill:loan"] = "Loans & finance", ["bill:other"] = Other,
        ["subscription:video"] = "Software & subscriptions", ["subscription:music"] = "Software & subscriptions",
        ["subscription:cloud-storage"] = "Software & subscriptions", ["subscription:software"] = "Software & subscriptions",
        ["subscription:news"] = "Software & subscriptions", ["subscription:gaming"] = "Software & subscriptions",
        ["subscription:fitness"] = "Health & medical", ["subscription:phone"] = "Phone & internet", ["subscription:internet"] = "Phone & internet",
        ["subscription:utilities"] = "Utilities", ["subscription:insurance"] = "Insurance", ["subscription:food"] = "Groceries & household",
        ["subscription:shopping"] = "Shopping", ["subscription:transport"] = "Travel & transport", ["subscription:other"] = Other,
    };

    public static string MappingKey(string source, string? sourceCategory) => $"{source}:{(sourceCategory ?? "other").Trim().ToLowerInvariant()}";

    public static Pack Build(
        TaxYearRange year,
        IReadOnlyList<SourceItem> all,
        IReadOnlyList<TaxCategory> categories,
        IReadOnlyDictionary<string, string> mapping,
        IReadOnlyDictionary<(string Source, int Id), string> overrides)
    {
        var known = categories.ToDictionary(c => c.Name, c => c.Deductible, StringComparer.Ordinal);
        string Resolve(string name) => known.ContainsKey(name) ? name : Other;
        bool Deductible(string name) => known.TryGetValue(name, out var d) && d;

        var inYear = all.Where(i => year.Contains(i.Date)).ToList();
        var kept = new List<SourceItem>();
        var skipped = 0;
        foreach (var item in inYear.OrderBy(i => Array.IndexOf(Sources, i.Source)).ThenBy(i => i.Date).ThenBy(i => i.SourceId))
        {
            if (kept.Any(k => k.Source != item.Source && IsSameSpend(k, item))) { skipped++; continue; }
            kept.Add(item);
        }

        var items = kept.OrderBy(i => i.Date).ThenBy(i => i.Merchant, StringComparer.OrdinalIgnoreCase).Select(i =>
        {
            var overridden = overrides.TryGetValue((i.Source, i.SourceId), out var o);
            // Items entered here carry one of the user's own categories; the others are mapped from their app's category.
            var mapped = i.Source == "manual" ? i.SourceCategory ?? Other : mapping.TryGetValue(MappingKey(i.Source, i.SourceCategory), out var m) ? m : Other;
            var category = Resolve(overridden ? o! : mapped);
            return new PackItem(i.Source, i.SourceId, i.Date.ToString("yyyy-MM-dd"), i.Merchant, i.Amount, i.Currency, i.SourceCategory, category, Deductible(category), overridden);
        }).ToList();

        // Never add different currencies together.
        var totals = items.GroupBy(i => i.Currency).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new CurrencyTotal(
            g.Key, g.Count(), g.Sum(i => i.Amount), g.Where(i => i.Deductible).Sum(i => i.Amount),
            g.GroupBy(i => i.Category).Select(c => new CategoryTotal(c.Key, Deductible(c.Key), c.Count(), c.Sum(i => i.Amount)))
                .OrderByDescending(c => c.Total).ToList())).ToList();

        var sources = Sources.Select(s => new SourceCount(s, inYear.Count(i => i.Source == s), kept.Count(i => i.Source == s))).ToList();
        return new Pack(year, sources, skipped, items, totals);
    }

    /// <summary>Same day, same amount and currency, and the same merchant (one name containing the other counts: "Netflix" and "NETFLIX.COM").</summary>
    public static bool IsSameSpend(SourceItem a, SourceItem b)
    {
        if (a.Date.Date != b.Date.Date || Math.Round(a.Amount, 2) != Math.Round(b.Amount, 2) || a.Currency != b.Currency) return false;
        var x = Squash(a.Merchant); var y = Squash(b.Merchant);
        if (x.Length == 0 || y.Length == 0) return false;
        return x == y || (Math.Min(x.Length, y.Length) >= 4 && (x.Contains(y) || y.Contains(x)));
    }

    private static string Squash(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", "");
}
