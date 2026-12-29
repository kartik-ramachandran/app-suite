using System.Text.Json;
using System.Text.RegularExpressions;
using HomeInventory.Api.Services;

namespace HomeInventory.Api.Features;

public sealed class InventoryItemRow
{
    public int Id { get; set; }
    public int? RoomId { get; set; }
    public string? Name { get; set; }
    public string? Category { get; set; }
    public string? Brand { get; set; }
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public int? Quantity { get; set; }
    public string? PurchaseDate { get; set; }
    public double? PurchasePrice { get; set; }
    public string? PurchaseCurrency { get; set; }
    public double? EstimatedValue { get; set; }
    public string? EstimatedCurrency { get; set; }
    public int ValueIsEstimate { get; set; }
    public string? Notes { get; set; }
    public int? ReceiptId { get; set; }
    public int? WarrantyId { get; set; }
    public long ImageLength { get; set; }
}

public sealed class InventoryRoomRow
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public string? Notes { get; set; }
    public long ImageLength { get; set; }
}

public sealed class ReceiptRef
{
    public int Id { get; set; }
    public string? Merchant { get; set; }
    public string? PurchaseDate { get; set; }
    public double? Total { get; set; }
    public string? Currency { get; set; }
    public string? ItemsJson { get; set; }
}

public sealed class WarrantyRef
{
    public int Id { get; set; }
    public string? Product { get; set; }
    public string? Brand { get; set; }
    public string? Retailer { get; set; }
    public string? PurchaseDate { get; set; }
    public string? ExpiryDate { get; set; }
}

public sealed record CurrencyTotal(string Currency, double Total);

public sealed record LinkSuggestion(int Id, string Label, string? Date, int Score, string Reason);

/// <summary>Values, totals and receipt/warranty matching for the inventory. Pure.</summary>
internal static partial class InventoryMath
{
    /// <summary>
    /// What an item is worth for insurance: its estimated value if there is one,
    /// otherwise what was paid, times the quantity. Null when neither is known.
    /// </summary>
    public static (double Amount, string Currency, bool Estimate)? Value(InventoryItemRow i)
    {
        var qty = Math.Max(1, i.Quantity ?? 1);
        if (i.EstimatedValue is { } e) return (Math.Round(e * qty, 2), i.EstimatedCurrency ?? i.PurchaseCurrency ?? "", i.ValueIsEstimate == 1);
        if (i.PurchasePrice is { } p) return (Math.Round(p * qty, 2), i.PurchaseCurrency ?? i.EstimatedCurrency ?? "", false);
        return null;
    }

    /// <summary>Totals by currency, largest first. Currencies are never added together.</summary>
    public static List<CurrencyTotal> Totals(IEnumerable<InventoryItemRow> items) =>
        items.Select(Value).Where(v => v != null).Select(v => v!.Value)
            .GroupBy(v => v.Currency, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CurrencyTotal(g.Key.ToUpperInvariant(), Math.Round(g.Sum(v => v.Amount), 2)))
            .OrderByDescending(t => t.Total).ToList();

    private static readonly HashSet<string> Stop = ["the", "and", "for", "with", "pty", "ltd", "inc", "limited", "store", "shop", "new"];

    public static HashSet<string> Tokens(params string?[] parts) =>
        parts.Where(p => !string.IsNullOrWhiteSpace(p))
            .SelectMany(p => WordRx().Matches(p!.ToLowerInvariant()).Select(m => m.Value))
            .Where(t => t.Length >= 3 && !Stop.Contains(t)).ToHashSet();

    private static int DateScore(string? a, string? b)
    {
        if (HomeInput.ParseDate(a) is not { } x || HomeInput.ParseDate(b) is not { } y) return 0;
        var days = Math.Abs((x - y).TotalDays);
        return days <= 3 ? 3 : days <= 31 ? 1 : 0;
    }

    /// <summary>Receipts that look like this item's purchase: shared words, a nearby date, the same price. Best first.</summary>
    public static List<LinkSuggestion> MatchReceipts(InventoryItemRow item, IEnumerable<ReceiptRef> receipts)
    {
        var mine = Tokens(item.Name, item.Brand, item.Model);
        var list = new List<LinkSuggestion>();
        foreach (var r in receipts)
        {
            var lines = ReceiptLines(r.ItemsJson);
            var words = Tokens([r.Merchant, .. lines.Select(l => l.Name)]);
            var shared = mine.Intersect(words).ToList();
            var score = shared.Count * 2 + DateScore(item.PurchaseDate, r.PurchaseDate);
            var reasons = new List<string>();
            if (shared.Count > 0) reasons.Add($"mentions {string.Join(", ", shared.Take(3))}");
            if (DateScore(item.PurchaseDate, r.PurchaseDate) > 0) reasons.Add("bought around the same date");
            if (item.PurchasePrice is { } price && price > 0
                && (Near(r.Total, price) || lines.Any(l => Near(l.Price, price))))
            { score += 2; reasons.Add("same price"); }
            // Words in common, or at least a date and price that both line up.
            if (score < 2 || (shared.Count == 0 && score < 4)) continue;
            list.Add(new LinkSuggestion(r.Id, $"{r.Merchant ?? "Receipt"}{(r.Total is { } t ? $" · {r.Currency} {t:0.00}" : "")}", r.PurchaseDate, score, string.Join("; ", reasons)));
        }
        return list.OrderByDescending(s => s.Score).ThenByDescending(s => s.Date, StringComparer.Ordinal).Take(5).ToList();
    }

    /// <summary>Warranties for the same product: shared name or brand words, a nearby purchase date. Best first.</summary>
    public static List<LinkSuggestion> MatchWarranties(InventoryItemRow item, IEnumerable<WarrantyRef> warranties)
    {
        var mine = Tokens(item.Name, item.Brand, item.Model);
        var list = new List<LinkSuggestion>();
        foreach (var w in warranties)
        {
            var shared = mine.Intersect(Tokens(w.Product, w.Brand)).ToList();
            if (shared.Count == 0) continue;
            var score = shared.Count * 2 + DateScore(item.PurchaseDate, w.PurchaseDate);
            var reason = $"mentions {string.Join(", ", shared.Take(3))}" + (DateScore(item.PurchaseDate, w.PurchaseDate) > 0 ? "; bought around the same date" : "");
            list.Add(new LinkSuggestion(w.Id, string.Join(" ", new[] { w.Brand, w.Product }.Where(x => !string.IsNullOrWhiteSpace(x))), w.ExpiryDate, score, reason));
        }
        return list.OrderByDescending(s => s.Score).Take(5).ToList();
    }

    private static bool Near(double? a, double b) => a is { } x && Math.Abs(x - b) <= Math.Max(0.01, b * 0.005);

    public static List<(string Name, double? Price)> ReceiptLines(string? itemsJson)
    {
        var lines = new List<(string, double?)>();
        if (string.IsNullOrWhiteSpace(itemsJson)) return lines;
        try
        {
            using var doc = JsonDocument.Parse(itemsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return lines;
            foreach (var el in doc.RootElement.EnumerateArray().Take(200))
                if (HomeInput.JsonString(el, "name", 200) is { } n) lines.Add((n, HomeInput.JsonNumber(el, "price")));
        }
        catch (JsonException) { /* a receipt with unreadable lines still matches on merchant and date */ }
        return lines;
    }

    /// <summary>"active" until the expiry date, then "expired"; null without one.</summary>
    public static string? WarrantyStatus(string? expiry, DateTime today) =>
        HomeInput.ParseDate(expiry) is { } e ? (e >= today ? "active" : "expired") : null;

    [GeneratedRegex(@"[a-z0-9]+")]
    private static partial Regex WordRx();
}
