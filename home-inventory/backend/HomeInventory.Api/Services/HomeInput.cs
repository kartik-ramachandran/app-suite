using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HomeInventory.Api.Services;

/// <summary>
/// Input clean-up shared by the Home &amp; everyday modules (Home log, Inventory,
/// Pets): trimming and capping text, strict yyyy-MM-dd dates, sane numbers, and
/// reading loosely-typed fields out of a model's JSON reply.
/// </summary>
internal static partial class HomeInput
{
    public const int MaxImageChars = 3_000_000;
    public const string DateFormat = "yyyy-MM-dd";

    /// <summary>Trimmed and capped; empty becomes null.</summary>
    public static string? Text(string? value, int max = 200)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var t = value.Trim();
        return t.Length > max ? t[..max] : t;
    }

    /// <summary>A yyyy-MM-dd date, or null when missing or not a real date.</summary>
    public static DateTime? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (v.Length > 10) v = v[..10];
        return DateTime.TryParseExact(v, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : null;
    }

    /// <summary>Normalised yyyy-MM-dd text, or null.</summary>
    public static string? Date(string? value) => ParseDate(value)?.ToString(DateFormat, CultureInfo.InvariantCulture);

    public static string Format(DateTime d) => d.ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>True when the value was given but is not a valid date (so the caller can 400).</summary>
    public static bool IsBadDate(string? value) => !string.IsNullOrWhiteSpace(value) && ParseDate(value) == null;

    public static double? Money(double? value) =>
        value is { } v && double.IsFinite(v) && v >= 0 && v < 1_000_000_000 ? Math.Round(v, 2) : null;

    public static int? Whole(int? value, int min, int max) => value is { } v && v >= min && v <= max ? v : null;

    /// <summary>Three-letter upper-case currency code, or null.</summary>
    public static string? Currency(string? value)
    {
        var t = Text(value, 8)?.ToUpperInvariant();
        return t != null && CurrencyRx().IsMatch(t) ? t : null;
    }

    public static bool IsDataImage(string? value) =>
        !string.IsNullOrEmpty(value) && value.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase);

    // ── Reading a model reply ───────────────────────────────────────────────

    public static string? JsonString(JsonElement o, string name, int max = 200)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(name, out var el)) return null;
        return el.ValueKind switch
        {
            JsonValueKind.String => Text(el.GetString(), max),
            JsonValueKind.Number => Text(el.GetRawText(), max),
            _ => null,
        };
    }

    public static double? JsonNumber(JsonElement o, string name)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(name, out var el)) return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var d)) return Money(d);
        if (el.ValueKind == JsonValueKind.String)
        {
            var s = NonNumberRx().Replace(el.GetString() ?? "", "");
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return Money(p);
        }
        return null;
    }

    public static string? JsonDate(JsonElement o, string name) => Date(JsonString(o, name, 40));

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyRx();

    [GeneratedRegex(@"[^0-9.\-]")]
    private static partial Regex NonNumberRx();
}
