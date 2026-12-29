using System.Text;
using System.Text.RegularExpressions;

namespace ContractExplainer.Api.Features;

/// <summary>Where a quote sits in the contract text: [Start, End) in the original string.</summary>
public sealed record QuoteSpan(int Start, int End);

/// <summary>
/// Checks that a quote the model gives really is in the contract. Matching
/// ignores case, runs of whitespace, curly vs straight quotes and dash styles;
/// an ellipsis ("…" or "...") stands for omitted text, so each piece must be
/// found in order. Returns the span in the original text, for highlighting.
/// </summary>
public static class QuoteLocator
{
    private static char Fold(char c) => c switch
    {
        '\u2018' or '\u2019' or '\u201A' or '\u201B' or '\u2032' or '`' or '\u00B4' => '\'',
        '\u201C' or '\u201D' or '\u201E' or '\u201F' or '\u2033' or '\u00AB' or '\u00BB' => '"',
        '\u2010' or '\u2011' or '\u2012' or '\u2013' or '\u2014' or '\u2015' or '\u2212' => '-',
        '\u00A0' or '\u2007' or '\u202F' => ' ',
        _ => char.ToLowerInvariant(c),
    };

    /// <summary>The folded text and, for each of its characters, the index it came from.</summary>
    private static (string Text, int[] Map) Normalise(string s)
    {
        var sb = new StringBuilder(s.Length);
        var map = new List<int>(s.Length);
        var pendingSpace = -1;
        for (var i = 0; i < s.Length; i++)
        {
            var c = Fold(s[i]);
            if (char.IsWhiteSpace(c)) { if (sb.Length > 0 && pendingSpace < 0) pendingSpace = i; continue; }
            if (pendingSpace >= 0) { sb.Append(' '); map.Add(pendingSpace); pendingSpace = -1; }
            sb.Append(c);
            map.Add(i);
        }
        return (sb.ToString(), map.ToArray());
    }

    private static readonly Regex Ellipsis = new(@"\s*(?:\u2026|\.\.\.+|\[\s*\.\.\.\s*\])\s*", RegexOptions.Compiled);

    public static QuoteSpan? Locate(string source, string? quote)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(quote)) return null;
        var (text, map) = Normalise(source);
        var trimmed = quote.Trim().Trim('"', '\u201C', '\u201D', '\'');
        var pieces = Ellipsis.Split(trimmed).Select(p => Normalise(p).Text.Trim()).Where(p => p.Length > 0).ToList();
        if (pieces.Count == 0 || pieces.Sum(p => p.Length) < 8) return null; // too short to prove anything

        int start = -1, end = -1, from = 0;
        foreach (var piece in pieces)
        {
            var at = text.IndexOf(piece, from, StringComparison.Ordinal);
            if (at < 0) return null;
            if (start < 0) start = at;
            end = at + piece.Length;
            from = end;
        }
        return new QuoteSpan(map[start], map[end - 1] + 1);
    }
}

/// <summary>
/// Splits a long contract into pieces the model can read, cutting at clause or
/// section headings where possible, with some overlap so a clause that runs
/// across a cut is still seen whole by one of the pieces.
/// </summary>
public static partial class ContractChunker
{
    [GeneratedRegex(@"^[ \t]*(?:(?:\d+(?:\.\d+)*\.?|[A-Z]\.|\([a-z0-9]+\))[ \t]+\S|(?i:clause|section|article|schedule|part|annex|appendix)\b[ \t]*[\w.]*|[A-Z][A-Z0-9 ,&'/-]{3,}$)", RegexOptions.Multiline)]
    private static partial Regex HeadingPattern();

    /// <summary>The contract's sections: text from one heading to the next.</summary>
    public static List<string> Sections(string text)
    {
        var starts = HeadingPattern().Matches(text).Select(m => m.Index).Where(i => i > 0).Distinct().ToList();
        var sections = new List<string>();
        var prev = 0;
        foreach (var s in starts)
        {
            if (s - prev > 0) sections.Add(text[prev..s]);
            prev = s;
        }
        sections.Add(text[prev..]);
        return sections.Where(s => s.Trim().Length > 0).ToList();
    }

    public static List<string> Chunk(string text, int maxChars, int overlap)
    {
        if (maxChars <= overlap * 2) throw new ArgumentException("maxChars must be well above the overlap.");
        if (text.Length <= maxChars) return [text];

        // Pieces no longer than the budget: whole sections, or long ones cut at paragraphs, then hard.
        var pieces = new List<string>();
        foreach (var section in Sections(text))
        {
            if (section.Length <= maxChars) { pieces.Add(section); continue; }
            foreach (var para in Regex.Split(section, @"(?<=\n\s*\n)"))
            {
                for (var i = 0; i < para.Length; i += maxChars)
                    pieces.Add(para.Substring(i, Math.Min(maxChars, para.Length - i)));
            }
        }

        var chunks = new List<string>();
        var current = new StringBuilder();
        foreach (var piece in pieces)
        {
            if (current.Length > 0 && current.Length + piece.Length > maxChars)
            {
                chunks.Add(current.ToString());
                var tail = current.ToString();
                current.Clear().Append(tail[Math.Max(0, tail.Length - overlap)..]);
            }
            current.Append(piece);
        }
        if (current.Length > 0 && (chunks.Count == 0 || current.Length > Math.Min(overlap, chunks[^1].Length)))
            chunks.Add(current.ToString());
        return chunks;
    }
}

/// <summary>Deadlines for giving notice: the day by which notice must be given for it to take effect in time.</summary>
public static class NoticeDeadlines
{
    /// <summary>
    /// <paramref name="eventDate"/> minus the notice period. Months are calendar
    /// months (31 March − 1 month = 28/29 February); weeks are 7 days.
    /// </summary>
    public static DateTime? Compute(DateTime eventDate, int amount, string? unit)
    {
        if (amount < 0 || amount > 1000) return null;
        return (unit ?? "").Trim().ToLowerInvariant() switch
        {
            "day" or "days" or "calendar days" => eventDate.AddDays(-amount),
            "business days" or "working days" => SubtractBusinessDays(eventDate, amount),
            "week" or "weeks" => eventDate.AddDays(-7 * amount),
            "month" or "months" => eventDate.AddMonths(-amount),
            "year" or "years" => eventDate.AddYears(-amount),
            _ => null,
        };
    }

    private static DateTime SubtractBusinessDays(DateTime d, int n)
    {
        while (n > 0)
        {
            d = d.AddDays(-1);
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) n--;
        }
        return d;
    }

    /// <summary>The last day of a term starting on <paramref name="start"/> and running <paramref name="months"/> months.</summary>
    public static DateTime TermEnd(DateTime start, int months) => start.AddMonths(months).AddDays(-1);
}
