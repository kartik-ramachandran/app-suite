using System.Globalization;
using System.Text.RegularExpressions;

namespace Subscriptions.Api.Features;

/// <summary>
/// Turns a statement description ("VISA PURCHASE 4835****1234 NETFLIX.COM 12/03 LOS GATOS CA")
/// into a stable merchant key ("NETFLIX") so the same service groups across
/// months, and guesses a category from it. Deterministic: no AI.
/// </summary>
public static class MerchantNormalizer
{
    private static readonly string[] Prefixes =
    {
        "VISA DEBIT PURCHASE", "VISA PURCHASE", "DEBIT CARD PURCHASE", "CARD PURCHASE", "POS PURCHASE", "EFTPOS PURCHASE",
        "RECURRING PAYMENT", "RECURRING CARD PAYMENT", "DIRECT DEBIT", "AUTOMATIC PAYMENT", "BILL PAYMENT", "PAYMENT TO",
        "CONTACTLESS", "TAP AND PAY", "PURCHASE", "EFTPOS", "POS", "DD", "AP", "VISA", "DEBIT", "CARD",
    };

    // Payment processors that put the real merchant after a "*".
    private static readonly Regex Processor = new(@"^(PAYPAL|PP|SQ|SP|TST|PY|ZTL|DNH|SUMUP|IZ|LS)\s*\*\s*", RegexOptions.Compiled);

    private static readonly HashSet<string> Trailing = new(StringComparer.Ordinal)
    {
        // Countries and US states that banks append, and company suffixes.
        "NZ", "NZL", "AU", "AUS", "US", "USA", "GB", "GBR", "UK", "CA", "IE", "SE", "NL", "DE", "FR", "LU", "SG", "IN", "JP", "HK", "IT", "ES", "CH", "BE", "DK", "NO", "FI",
        "AL", "AK", "AZ", "AR", "CO", "CT", "DE", "FL", "GA", "HI", "ID", "IL", "IA", "KS", "KY", "LA", "ME", "MD", "MA", "MI", "MN", "MS", "MO", "MT", "NE", "NV", "NH", "NJ", "NM", "NY",
        "NC", "ND", "OH", "OK", "OR", "PA", "RI", "SC", "SD", "TN", "TX", "UT", "VT", "VA", "WA", "WV", "WI", "WY", "NSW", "VIC", "QLD", "TAS", "ACT",
        "AUCKLAND", "WELLINGTON", "CHRISTCHURCH", "HAMILTON", "DUNEDIN", "SYDNEY", "MELBOURNE", "BRISBANE", "PERTH", "ADELAIDE", "LONDON", "DUBLIN",
        "STOCKHOLM", "AMSTERDAM", "LUXEMBOURG", "SINGAPORE", "TORONTO", "VANCOUVER", "NEW YORK", "SAN FRANCISCO", "LOS GATOS", "SEATTLE", "CUPERTINO", "MOUNTAIN VIEW",
        "PTY", "LTD", "LIMITED", "INC", "LLC", "CORP", "PLC", "GMBH", "BV", "SARL", "CO", "COM", "NET", "ORG", "WWW", "HELP", "BILL", "ONLINE", "INTERNET",
    };

    private static readonly HashSet<string> Noise = new(StringComparer.Ordinal) { "REF", "REFERENCE", "TXN", "ID", "NO", "AUTH", "TRN" };

    private const string Months = "JAN|FEB|MAR|APR|MAY|JUN|JUL|AUG|SEP|SEPT|OCT|NOV|DEC";

    public static string Key(string? description)
    {
        var s = (description ?? string.Empty).ToUpperInvariant().Trim();
        s = Regex.Replace(s, @"HTTPS?://", " ");
        // Masked cards and card refs: 4835****1234, XXXX1234, *1234, CARD 1234.
        s = Regex.Replace(s, @"\b\d{4,6}[\*X]{2,}\d{2,4}\b|[\*X]{3,}\d{2,4}\b|\*\d{3,4}\b|\bCARD\s*(NO\.?\s*)?\d{4}\b", " ");
        // Dates and times.
        s = Regex.Replace(s, @"\b\d{4}-\d{2}-\d{2}\b|\b\d{1,2}[/\-.]\d{1,2}([/\-.]\d{2,4})?\b|\b\d{1,2}:\d{2}(:\d{2})?\b", " ");
        s = Regex.Replace(s, $@"\b\d{{1,2}}\s?({Months})(\s?\d{{2,4}})?\b|\b({Months})\s?\d{{1,2}}\b", " ");
        s = s.Trim();
        foreach (var p in Prefixes)
            if (s.StartsWith(p + " ", StringComparison.Ordinal)) { s = s[p.Length..].Trim(); }
        s = Processor.Replace(s, "");
        // Domains: NETFLIX.COM → NETFLIX, SPOTIFY.CO.NZ → SPOTIFY.
        s = Regex.Replace(s, @"\.(COM|NET|ORG|IO|TV|APP|CO)(\.[A-Z]{2})?\b", " ");
        s = s.Replace("WWW.", " ");

        var tokens = Regex.Split(s, @"[^A-Z0-9&+]+")
            .Where(t => t.Length > 0)
            .Where(t => !IsReference(t) && !Noise.Contains(t))
            .ToList();
        while (tokens.Count > 1 && (Trailing.Contains(tokens[^1]) || (tokens.Count > 2 && Trailing.Contains(tokens[^2] + " " + tokens[^1]))))
        {
            if (tokens.Count > 2 && Trailing.Contains(tokens[^2] + " " + tokens[^1])) tokens.RemoveAt(tokens.Count - 1);
            tokens.RemoveAt(tokens.Count - 1);
        }
        while (tokens.Count > 1 && Prefixes.Contains(tokens[0])) tokens.RemoveAt(0);
        var key = string.Join(' ', tokens.Take(3));
        if (key.Length == 0) key = Regex.Replace(s, @"\s+", " ").Trim();
        return key.Length > 60 ? key[..60] : key;
    }

    /// <summary>Reference numbers and transaction ids: long digit runs, or long mixes of letters and digits.</summary>
    private static bool IsReference(string t)
    {
        var digits = t.Count(char.IsDigit);
        if (digits == 0) return false;
        if (digits == t.Length) return true;
        return digits >= 3 || t.Length >= 6;
    }

    private static readonly Dictionary<string, string> Brands = new(StringComparer.Ordinal)
    {
        ["NETFLIX"] = "Netflix", ["SPOTIFY"] = "Spotify", ["YOUTUBE"] = "YouTube", ["YOUTUBEPREMIUM"] = "YouTube Premium",
        ["DISNEY"] = "Disney+", ["DISNEYPLUS"] = "Disney+", ["HBO"] = "HBO Max", ["ICLOUD"] = "iCloud", ["DROPBOX"] = "Dropbox",
        ["AMAZON PRIME"] = "Amazon Prime", ["AMZN PRIME"] = "Amazon Prime", ["PRIMEVIDEO"] = "Prime Video", ["NEON"] = "Neon",
        ["XBOX"] = "Xbox", ["PLAYSTATION"] = "PlayStation", ["ADOBE"] = "Adobe", ["MICROSOFT"] = "Microsoft", ["GITHUB"] = "GitHub",
        ["OPENAI"] = "OpenAI", ["CHATGPT"] = "ChatGPT", ["AUDIBLE"] = "Audible", ["KINDLE"] = "Kindle", ["DEEZER"] = "Deezer",
        ["TIDAL"] = "Tidal", ["APPLE"] = "Apple", ["GOOGLE"] = "Google", ["NYTIMES"] = "New York Times", ["1PASSWORD"] = "1Password",
    };

    /// <summary>A readable name for a key: known brands spelt properly, everything else in title case.</summary>
    public static string DisplayName(string key)
    {
        if (Brands.TryGetValue(key, out var exact)) return exact;
        var words = key.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w =>
            Brands.TryGetValue(w, out var b) ? b : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(w.ToLowerInvariant()));
        var name = string.Join(' ', words);
        return name.Length == 0 ? "Subscription" : name;
    }

    public static readonly string[] Categories =
    {
        "video", "music", "cloud-storage", "software", "news", "gaming", "fitness", "phone", "internet",
        "utilities", "insurance", "food", "shopping", "transport", "other",
    };

    /// <summary>Categories where holding two at once is worth questioning (two music services, say).</summary>
    public static readonly HashSet<string> DuplicateProne = new() { "video", "music", "cloud-storage", "news", "gaming", "fitness" };

    private static readonly (string Category, string[] Words)[] CategoryWords =
    {
        ("video", new[] { "NETFLIX", "DISNEY", "HBO", "HULU", "NEON", "PRIMEVIDEO", "PRIME VIDEO", "PARAMOUNT", "STAN", "BINGE", "APPLE TV", "CRUNCHYROLL", "SKY GO", "NOW TV", "YOUTUBE" }),
        ("music", new[] { "SPOTIFY", "APPLE MUSIC", "DEEZER", "TIDAL", "AUDIBLE", "PANDORA", "SOUNDCLOUD" }),
        ("cloud-storage", new[] { "ICLOUD", "DROPBOX", "GOOGLE STORAGE", "GOOGLE ONE", "ONEDRIVE", "BACKBLAZE", "BOX" }),
        ("software", new[] { "ADOBE", "MICROSOFT", "MSFT", "GITHUB", "OPENAI", "CHATGPT", "1PASSWORD", "NOTION", "CANVA", "ZOOM", "SLACK", "JETBRAINS", "ANTHROPIC", "CLAUDE", "LASTPASS", "XERO", "GRAMMARLY" }),
        ("news", new[] { "NYTIMES", "NEW YORK TIMES", "GUARDIAN", "HERALD", "ECONOMIST", "MEDIUM", "SUBSTACK", "STUFF", "WSJ", "WASHINGTON POST" }),
        ("gaming", new[] { "XBOX", "PLAYSTATION", "NINTENDO", "STEAM", "EA PLAY", "UBISOFT" }),
        ("fitness", new[] { "GYM", "FITNESS", "STRAVA", "PELOTON", "LES MILLS", "ANYTIME", "FITBIT", "MYFITNESSPAL", "HEADSPACE", "CALM" }),
        ("phone", new[] { "VODAFONE", "ONE NZ", "SPARK", "2DEGREES", "TELSTRA", "OPTUS", "VERIZON", "T-MOBILE", "AT&T", "MOBILE" }),
        ("internet", new[] { "BROADBAND", "FIBRE", "FIBER", "INTERNET", "ORCON", "SLINGSHOT", "SKINNY" }),
        ("utilities", new[] { "POWER", "ENERGY", "ELECTRIC", "GAS", "WATER", "MERCURY", "CONTACT", "GENESIS", "MERIDIAN", "ORIGIN", "AGL" }),
        ("insurance", new[] { "INSURANCE", "ASSURANCE", "AA INS", "AMI", "TOWER", "STATE INS", "SOUTHERN CROSS", "NIB", "AIA" }),
        ("food", new[] { "HELLOFRESH", "MY FOOD BAG", "UBER EATS", "DOORDASH", "DELIVEROO", "MENULOG" }),
        ("shopping", new[] { "AMAZON", "AMZN", "PRIME" }),
        ("transport", new[] { "UBER ONE", "LIME", "PARKING", "TOLL" }),
    };

    public static string GuessCategory(string key)
    {
        foreach (var (category, words) in CategoryWords)
            if (words.Any(w => w.Length <= 4 ? Regex.IsMatch(key, $@"(^|\s){Regex.Escape(w)}(\s|$)") : key.Contains(w, StringComparison.Ordinal)))
                return category;
        return "other";
    }
}
