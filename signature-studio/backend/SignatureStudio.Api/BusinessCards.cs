using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SignatureStudio.Api;

/// <summary>A business card design: front and back as print-size SVG.</summary>
public record CardOption(string Id, string Name, string Style, string Front, string? Back, string Size);

public record CardRequest(SignatureDetails? Details, string? ImageKind, string[]? Palette, string? Feel, string[]? Avoid, int? Count, string? Size, string? Reference = null);

/// <summary>
/// Business cards, designed by the same AI as the signatures. Each card is an
/// SVG at print resolution (300 dpi) so it can be previewed, printed at true
/// size, saved as a PNG or handed to a print shop.
/// </summary>
public static class BusinessCards
{
    /// <summary>Card sizes at 300 dpi: US 3.5 × 2 in, European 85 × 55 mm.</summary>
    public static (int W, int H, string Label) SizeOf(string? size) =>
        size == "eu" ? (1004, 650, "85 × 55 mm (European)") : (1050, 600, "3.5 × 2 in (US)");

    /// <summary>Layout ideas handed out across the two batches, so the ten differ.</summary>
    private static readonly string[] Layouts =
    [
        "logo or photo left, name and details right, thin coloured rule between",
        "name large in the top-left, details in a neat column bottom-right",
        "full-bleed colour front with the logo centred; details on a white back",
        "minimal: lots of white space, name and title only on the front",
        "vertical (portrait-feeling) arrangement with stacked details",
        "colour band along the bottom edge holding the contact details",
        "split card: colour panel one side, white panel the other",
        "elegant serif name, small caps title, hairline border inset from the edge",
        "bold geometric shape from the brand colours behind the name",
        "photo or logo in a circle top-centre, everything centred below",
    ];

    public static async Task<(List<CardOption> Options, string? Error)> GenerateBatch(AiClient ai, CardRequest req, int count, string[] layouts, int batch, CancellationToken ct)
    {
        var reference = AiClient.Picture.FromDataUrl(req.Reference);
        var (w, h, label) = SizeOf(req.Size);
        var image = req.ImageKind switch
        {
            "logo" => "There is a company LOGO. Place it with <image href=\"{{IMAGE}}\" x=\"...\" y=\"...\" width=\"...\" height=\"...\" preserveAspectRatio=\"xMidYMid meet\"/> on the front and/or back.",
            "photo" => "There is a PHOTO of the person. Place it with <image href=\"{{IMAGE}}\" .../> clipped to a circle or rounded square using a <clipPath>, on the front.",
            _ => "There is no image: design typographic cards.",
        };
        var palette = req.Palette is { Length: > 0 } ? $"Brand colours from the image: {string.Join(", ", req.Palette.Take(4))}. Build each design around them." : "No brand colours given: pick tasteful, professional colours.";
        var avoid = req.Avoid is { Length: > 0 } ? $"These designs already exist — make every new one clearly different: {string.Join("; ", req.Avoid.Take(40))}." : "";

        // $$$: {{{x}}} inserts a value; single and double braces (JSON, {{IMAGE}}) stay as written.
        var system = $$$"""
            You design printed business cards.
            Reply with ONLY a JSON object: {"options":[{"name":"...","style":"...","front":"<svg ...>...</svg>","back":"<svg ...>...</svg>"}]} — no prose, no code fences.
            Rules for every "front" and "back":
            - A complete SVG: <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {{{w}}} {{{h}}}" width="{{{w}}}" height="{{{h}}}">. That is {{{label}}} at 300 dpi.
            - Start with a full-size background <rect width="{{{w}}}" height="{{{h}}}" .../>.
            - Keep all text at least 60 units inside every edge (the printer's safe zone). Text sizes: name 56–80, title 30–40, details 26–32.
            - Elements allowed: svg, g, defs, rect, circle, ellipse, line, polyline, polygon, path, text, tspan, image, clipPath, linearGradient, radialGradient, stop. Nothing else — no foreignObject, style, script, filter, or external links.
            - Fonts: font-family from Arial, Helvetica, Verdana, Georgia, "Times New Roman", "Trebuchet MS" only. Estimate text widths so nothing overflows or overlaps.
            - Use ONLY the facts given. Never invent a phone number, address, website or title.
            - The only image allowed is the one described, as href="{{IMAGE}}".
            - "back" may be simple (logo, company, tagline or website) but must suit the front. Use null for "back" only if a back would add nothing.
            - "name" is a 2–4 word name for the design; "style" is one short sentence on how it looks.
            """;
        var user = $"""
            Design {count} different business cards for this person:
            {FactsOf(req.Details!).ToJsonString(new JsonSerializerOptions { WriteIndented = true })}

            {image}
            {palette}
            Overall feel they asked for: {(string.IsNullOrWhiteSpace(req.Feel) ? "professional and modern" : req.Feel)}.
            {(reference is null ? $"Use a different layout for each, drawing on these: {string.Join("; ", layouts)}." : Reference.Instructions("business card", batch))}
            {avoid}
            """;

        var text = await ai.CompleteAsync(system, user, ct, reference);
        var list = new List<CardOption>();
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return (list, "The AI's answer wasn't in the expected shape.");
        JsonNode? root;
        try { root = JsonNode.Parse(text[start..(end + 1)]); } catch (JsonException) { return (list, "The AI's answer wasn't in the expected shape."); }
        foreach (var o in root?["options"]?.AsArray() ?? [])
        {
            var front = SanitizeSvg(o?["front"]?.GetValue<string>());
            if (front is null) continue;
            string? back = null;
            if (o?["back"] is JsonValue bv && bv.TryGetValue<string>(out var b)) back = SanitizeSvg(b);
            list.Add(new CardOption(Guid.NewGuid().ToString("n")[..12], o?["name"]?.GetValue<string>() ?? "Business card",
                o?["style"]?.GetValue<string>() ?? "", front, back, req.Size == "eu" ? "eu" : "us"));
        }
        return (list, list.Count == 0 ? "No designs came back." : null);
    }

    public static (string[] First, string[] Second) SplitLayouts() =>
        (Layouts.Take(Layouts.Length / 2).ToArray(), Layouts.Skip(Layouts.Length / 2).ToArray());

    /// <summary>
    /// Keeps a card to plain drawing: no scripts, foreign content, styles,
    /// event handlers or outside links. (The page also shows cards as images,
    /// where nothing in an SVG can run.)
    /// </summary>
    public static string? SanitizeSvg(string? svg)
    {
        if (string.IsNullOrWhiteSpace(svg)) return null;
        var s = svg.Trim();
        var open = s.IndexOf("<svg", StringComparison.OrdinalIgnoreCase);
        var close = s.LastIndexOf("</svg>", StringComparison.OrdinalIgnoreCase);
        if (open < 0 || close < open) return null;
        s = s[open..(close + 6)];
        const string Blocked = "script|style|foreignObject|iframe|object|embed|link|meta|a|animate|animateTransform|animateMotion|set|use|filter|feImage";
        s = Regex.Replace(s, $@"<\s*({Blocked})\b[^>]*>[\s\S]*?<\s*/\s*\1\s*>", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, $@"<\s*/?\s*({Blocked})\b[^>]*>", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+on[a-z]+\s*=\s*(""[^""]*""|'[^']*'|[^\s>]+)", "", RegexOptions.IgnoreCase);
        // Images and links may only point at the uploaded picture or inside the card.
        s = Regex.Replace(s, @"(xlink:href|href)\s*=\s*([""'])(?!\{\{IMAGE\}\}|#|data:image/(png|jpeg|gif|webp);)[^""']*\2", "$1=$2#$2", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"url\(\s*['""]?(?!#)[^)]*\)", "none", RegexOptions.IgnoreCase);
        if (!s.Contains("xmlns=", StringComparison.Ordinal)) s = s.Replace("<svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"");
        return s;
    }

    /// <summary>The person's details as JSON facts, leaving out anything empty.</summary>
    public static JsonObject FactsOf(SignatureDetails d)
    {
        var facts = new JsonObject
        {
            ["fullName"] = d.FullName, ["jobTitle"] = d.JobTitle, ["company"] = d.Company, ["department"] = d.Department,
            ["email"] = d.Email, ["phone"] = d.Phone, ["mobile"] = d.Mobile, ["website"] = d.Website,
            ["address"] = d.Address, ["tagline"] = d.Tagline, ["pronouns"] = d.Pronouns,
            ["linkedin"] = d.LinkedIn, ["twitter"] = d.Twitter, ["instagram"] = d.Instagram, ["github"] = d.GitHub,
            ["calendarLink"] = d.CalendarLink, ["disclaimer"] = d.Disclaimer,
        };
        foreach (var key in facts.Select(p => p.Key).ToList())
            if (string.IsNullOrWhiteSpace(facts[key]?.GetValue<string>())) facts.Remove(key);
        return facts;
    }
}

/// <summary>
/// "Copy this format": the person uploads a signature or card they like. The
/// first batch copies its format closely; the second varies it. Only the format
/// is copied — never the reference's own words, names, logos or contact details.
/// </summary>
public static class Reference
{
    public static string Instructions(string what, int batch) => $"""
        The attached picture is a {what} the person likes. Copy its FORMAT: the layout and arrangement, the order and grouping of the details,
        proportions and spacing, the typographic style (weights, sizes, case, serif or sans), dividers, bands and shapes, and how colour is used.
        Do NOT copy anything written in it — no names, titles, companies, phone numbers, addresses, slogans or logos from the picture.
        Fill the format with THIS person's details and picture only. If brand colours were given above, use them in place of the reference's colours; otherwise keep the reference's colour scheme.
        {(batch == 0
            ? "Make these as close to the reference's format as you can — each a faithful recreation, differing only in small touches."
            : "Make these variations on the reference's format: keep its structure and spirit, but vary emphasis, spacing, colour treatment or the position of the picture.")}
        Name each design after what it keeps from the reference (e.g. "Reference, close copy" or "Reference, bolder name").
        """;
}
