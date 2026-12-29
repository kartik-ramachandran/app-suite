using System.Text.Json;
using HomeInventory.Api.Services;

namespace HomeInventory.Api.Features;

/// <summary>One thing the model can see in a room photo, with a replacement value range. A suggestion only.</summary>
public sealed record SeenItem(string Name, string Category, string? Brand, int Quantity, double? EstimatedLow, double? EstimatedHigh, string Currency);

public sealed record RoomScan(IReadOnlyList<SeenItem> Items, string Currency);

internal static class InventoryScan
{
    public static readonly string[] Categories =
        ["furniture", "electronics", "appliances", "kitchenware", "clothing", "jewellery", "art", "tools", "sports", "books-media", "decor", "other"];

    public static string Prompt(string currency) => $@"You list the household contents visible in a photo of a room, for a home insurance inventory.
List each distinct item worth recording (skip fixtures like walls, windows, built-in cupboards). For each give an approximate NEW replacement value range in {currency}.
Only name a brand if a logo or label is clearly visible. Return ONLY JSON (no fences):
{{ ""items"": [ {{ ""name"": ""3-seater fabric sofa"", ""category"": ""{string.Join(" | ", Categories)}"", ""brand"": """", ""quantity"": 1,
  ""estimatedLow"": 800, ""estimatedHigh"": 1500 }} ] }}
At most 40 items. If the photo is not of a room or household items, return {{""error"":""not-room""}}.";

    public static RoomScan Parse(string? raw, string currency)
    {
        JsonElement r;
        try { r = JsonDocument.Parse(LlmJson.ExtractJsonOrEmptyObject(raw)).RootElement.Clone(); }
        catch (JsonException) { throw new UserFacingException("Couldn't make out the items in that photo. Try another."); }
        if (r.ValueKind == JsonValueKind.Object && HomeInput.JsonString(r, "error") is not null)
            throw new UserFacingException("That doesn't look like a room. Try a photo that shows your belongings.");
        var arr = r.ValueKind == JsonValueKind.Array ? r : r.ValueKind == JsonValueKind.Object && r.TryGetProperty("items", out var a) ? a : default;
        if (arr.ValueKind != JsonValueKind.Array) throw new UserFacingException("Couldn't make out the items in that photo. Try another.");

        var items = new List<SeenItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in arr.EnumerateArray().Take(40))
        {
            if (HomeInput.JsonString(el, "name", 120) is not { } name || !seen.Add(name)) continue;
            var cat = HomeInput.JsonString(el, "category")?.ToLowerInvariant();
            var low = HomeInput.JsonNumber(el, "estimatedLow");
            var high = HomeInput.JsonNumber(el, "estimatedHigh");
            if (low is { } l && high is { } h && h < l) (low, high) = (high, low);
            var qty = HomeInput.JsonNumber(el, "quantity") is { } q && q is >= 1 and <= 999 ? (int)q : 1;
            items.Add(new SeenItem(name, cat != null && Categories.Contains(cat) ? cat : "other", HomeInput.JsonString(el, "brand", 60), qty, low, high ?? low, currency));
        }
        if (items.Count == 0) throw new UserFacingException("No items could be picked out of that photo. Try one with more of the room in view.");
        return new RoomScan(items, currency);
    }
}
