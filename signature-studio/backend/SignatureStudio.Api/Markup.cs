using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace SignatureStudio.Api;

/// <summary>
/// What the AI returns is shown in the page, pasted into email and saved to files
/// people open, so it is parsed and only known-harmless markup is kept (pattern
/// matching alone misses things like &lt;img/onerror=...&gt;). Cleaning something
/// twice gives the same result, which the screens rely on to match saved designs.
/// </summary>
public static class Markup
{
    /// <summary>Where the page puts the person's own logo or photo.</summary>
    private const string ImagePlaceholder = "{{IMAGE}}";

    private static readonly Ganss.Xss.HtmlSanitizer Html = CreateHtmlSanitizer();

    private static Ganss.Xss.HtmlSanitizer CreateHtmlSanitizer()
    {
        var sanitizer = new Ganss.Xss.HtmlSanitizer();
        foreach (var tag in new[] { "form", "input", "button", "textarea", "select", "option", "optgroup", "fieldset", "style", "audio", "video", "source" })
            sanitizer.AllowedTags.Remove(tag);
        sanitizer.AllowedAttributes.Add("role");
        foreach (var scheme in new[] { "mailto", "tel", "data" }) sanitizer.AllowedSchemes.Add(scheme);
        sanitizer.FilterUrl += (_, e) =>
        {
            var url = (e.OriginalUrl ?? "").Trim();
            if (url == ImagePlaceholder) e.SanitizedUrl = url;
            else if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && !IsPicture(url)) e.SanitizedUrl = null;
        };
        return sanitizer;
    }

    /// <summary>An email signature: tables, text, links and pictures.</summary>
    public static string CleanHtml(string html) => Html.Sanitize(html).Trim();

    private static readonly HashSet<string> SvgElements = new(StringComparer.Ordinal)
    {
        "svg", "g", "defs", "title", "desc", "rect", "circle", "ellipse", "line", "polyline", "polygon", "path", "text", "tspan", "textPath",
        "image", "clipPath", "mask", "pattern", "linearGradient", "radialGradient", "stop",
    };

    /// <summary>
    /// A business card: plain drawing only, with pictures and references pointing at
    /// the uploaded picture or inside the card. Null if it isn't a readable SVG.
    /// </summary>
    public static string? CleanSvg(string? svg)
    {
        if (string.IsNullOrWhiteSpace(svg)) return null;
        var open = svg.IndexOf("<svg", StringComparison.OrdinalIgnoreCase);
        var close = svg.LastIndexOf("</svg>", StringComparison.OrdinalIgnoreCase);
        if (open < 0 || close < open) return null;
        var text = svg[open..(close + 6)];
        if (!text.Contains("xmlns=", StringComparison.Ordinal)) text = text.Replace("<svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"");
        // The AI writes HTML habits into XML: named entities and bare ampersands.
        text = Regex.Replace(text, "&(?!(?:amp|lt|gt|quot|apos);)[A-Za-z][A-Za-z0-9]*;", m => WebUtility.HtmlDecode(m.Value));
        text = Regex.Replace(text, "&(?!(?:amp|lt|gt|quot|apos|#[0-9]+|#x[0-9A-Fa-f]+);)", "&amp;");

        XElement root;
        try
        {
            var names = new XmlNamespaceManager(new NameTable());
            names.AddNamespace("xlink", "http://www.w3.org/1999/xlink");
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true };
            using var reader = XmlReader.Create(new StringReader(text), settings, new XmlParserContext(null, names, null, XmlSpace.None));
            root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException) { return null; }
        if (root.Name.LocalName != "svg") return null;

        foreach (var element in root.DescendantsAndSelf().ToList())
        {
            if (element.Name.NamespaceName != "http://www.w3.org/2000/svg" || !SvgElements.Contains(element.Name.LocalName))
            {
                if (element == root) return null;
                element.Remove();
                continue;
            }
            foreach (var attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration && !IsSafe(a)).ToList())
                attribute.Remove();
        }
        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static bool IsSafe(XAttribute attribute)
    {
        var name = attribute.Name.LocalName;
        var value = attribute.Value.Trim();
        if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase) || name is "base") return false;
        if (name is "href" or "src") return value == ImagePlaceholder || value.StartsWith('#') || IsPicture(value);
        // url(#gradient) is fine; anything else in url(), or an escape hiding one, could load from outside.
        return !Regex.IsMatch(value, @"url\(\s*['""]?\s*(?!['""#\s])", RegexOptions.IgnoreCase) && !(name == "style" && (value.Contains('\\') || value.Contains('@')));
    }

    private static bool IsPicture(string url) => AiClient.Picture.FromDataUrl(url) is not null;
}
