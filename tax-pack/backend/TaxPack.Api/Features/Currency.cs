using System.Text.RegularExpressions;

namespace TaxPack.Api.Features;

/// <summary>Currency codes as the other apps wrote them: a code, a symbol, or nothing.</summary>
public static class Currency
{
    private static readonly Dictionary<string, string> Symbols = new()
    {
        ["£"] = "GBP", ["€"] = "EUR", ["¥"] = "JPY", ["₹"] = "INR", ["NZ$"] = "NZD", ["A$"] = "AUD", ["AU$"] = "AUD",
        ["US$"] = "USD", ["C$"] = "CAD", ["CA$"] = "CAD", ["S$"] = "SGD", ["HK$"] = "HKD",
    };

    /// <summary>A three-letter code, the ambiguous "$" as written, or "" when unknown. Different currencies are never added together.</summary>
    public static string Normalise(string? raw)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        if (s.Length == 0) return "";
        if (s == "$") return "$";
        if (Symbols.TryGetValue(s, out var code)) return code;
        return Regex.IsMatch(s, "^[A-Z]{3}$") ? s : s.Length <= 8 ? s : "";
    }

    public static bool IsCode(string? s) => s != null && Regex.IsMatch(s, "^[A-Z]{3}$");
}
