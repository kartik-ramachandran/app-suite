using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using People.Api.Models;

namespace People.Api.Services;

/// <summary>
/// Reads pasted vCards (versions 2.1, 3.0 and 4.0): name, email, phones,
/// organisation, title, birthday, website, address and note. Pure text
/// handling, no I/O. Anything it doesn't understand is ignored.
/// </summary>
public static partial class VCard
{
    public const int MaxCards = 1000;
    public const int MaxChars = 1_000_000;

    public static List<CardContactInput> Parse(string? text)
    {
        var cards = new List<CardContactInput>();
        if (string.IsNullOrWhiteSpace(text)) return cards;
        if (text.Length > MaxChars) throw new ArgumentException("That's more than 1 MB of text; paste fewer contacts at a time.");

        CardContactInput? card = null;
        string? fn = null, n = null;
        foreach (var line in Unfold(text))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var head = line[..colon];
            var value = line[(colon + 1)..];
            var parts = head.Split(';');
            var name = parts[0];
            var dot = name.LastIndexOf('.');          // "item1.EMAIL" (Apple's grouping)
            if (dot >= 0) name = name[(dot + 1)..];
            name = name.ToUpperInvariant();
            var parameters = parts.Skip(1).Select(p => p.ToUpperInvariant()).ToList();
            if (parameters.Any(p => p.Contains("QUOTED-PRINTABLE"))) value = QuotedPrintable(value);

            if (name == "BEGIN" && value.Trim().Equals("VCARD", StringComparison.OrdinalIgnoreCase)) { card = new CardContactInput(); fn = n = null; continue; }
            if (card == null) continue;
            switch (name)
            {
                case "END":
                    card.Name = Clean(fn) ?? NameFromN(n);
                    if (!string.IsNullOrWhiteSpace(card.Name) || !string.IsNullOrWhiteSpace(card.Email)) cards.Add(card);
                    card = null;
                    if (cards.Count >= MaxCards) return cards;
                    break;
                case "FN": fn = Unescape(value); break;
                case "N": n = value; break;
                case "EMAIL": card.Email ??= Clean(Unescape(value)); break;
                case "TEL":
                    var phone = Clean(Unescape(value).Replace("tel:", "", StringComparison.OrdinalIgnoreCase));
                    if (phone == null) break;
                    if (parameters.Any(p => p.Contains("CELL")) && card.Mobile == null) card.Mobile = phone;
                    else if (card.Phone == null) card.Phone = phone;
                    else card.Mobile ??= phone;
                    break;
                case "ORG": card.Company ??= Clean(Unescape(SplitStructured(value).FirstOrDefault() ?? "")); break;
                case "TITLE": card.Title ??= Clean(Unescape(value)); break;
                case "BDAY": card.Birthday ??= Birthday(value); break;
                case "URL": card.Website ??= Clean(Unescape(value)); break;
                case "ADR":
                    var adr = string.Join(", ", SplitStructured(value).Select(Unescape).Select(s => s.Trim()).Where(s => s.Length > 0));
                    card.Address ??= Clean(adr);
                    break;
                case "NOTE": card.Note ??= Clean(Unescape(value), 2000); break;
            }
        }
        return cards;
    }

    /// <summary>Joins folded lines (a line starting with a space or tab continues the one before).</summary>
    private static IEnumerable<string> Unfold(string text)
    {
        var sb = new StringBuilder();
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t') && sb.Length > 0) { sb.Append(raw, 1, raw.Length - 1); continue; }
            if (sb.Length > 0) yield return sb.ToString();
            sb.Clear().Append(raw);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    /// <summary>Splits on unescaped semicolons.</summary>
    private static List<string> SplitStructured(string value)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length) { sb.Append(value[i]).Append(value[++i]); continue; }
            if (value[i] == ';') { list.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(value[i]);
        }
        list.Add(sb.ToString());
        return list;
    }

    private static string Unescape(string v) =>
        v.Replace("\\n", "\n").Replace("\\N", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\:", ":").Replace("\\\\", "\\");

    private static string? NameFromN(string? n)
    {
        if (string.IsNullOrWhiteSpace(n)) return null;
        var p = SplitStructured(n).Select(Unescape).Select(s => s.Trim()).ToList();
        // N: Family;Given;Additional;Prefix;Suffix
        var parts = new[] { p.ElementAtOrDefault(3), p.ElementAtOrDefault(1), p.ElementAtOrDefault(2), p.ElementAtOrDefault(0), p.ElementAtOrDefault(4) };
        return Clean(string.Join(' ', parts.Where(s => !string.IsNullOrWhiteSpace(s))));
    }

    /// <summary>"1990-02-14", "19900214", "--0214", "--02-14" → "1990-02-14" / "02-14".</summary>
    public static string? Birthday(string value)
    {
        var v = value.Trim();
        if (v.Length >= 10 && DateOnly.TryParseExact(v[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (v.Length >= 8 && DateOnly.TryParseExact(v[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d2)) return d2.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var m = YearlessBirthday().Match(v);
        return m.Success ? $"{m.Groups[1].Value}-{m.Groups[2].Value}" : null;
    }

    private static string QuotedPrintable(string v)
    {
        var bytes = new List<byte>();
        for (var i = 0; i < v.Length; i++)
        {
            if (v[i] == '=' && i + 2 < v.Length
                && Uri.IsHexDigit(v.ElementAtOrDefault(i + 1)) && Uri.IsHexDigit(v.ElementAtOrDefault(i + 2)))
            {
                bytes.Add(Convert.ToByte(v.Substring(i + 1, 2), 16));
                i += 2;
                continue;
            }
            bytes.AddRange(Encoding.UTF8.GetBytes(v[i].ToString()));
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static string? Clean(string? s, int max = 300)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        return s.Length > max ? s[..max] : s;
    }

    [GeneratedRegex(@"^--(\d{2})-?(\d{2})$")]
    private static partial Regex YearlessBirthday();
}
