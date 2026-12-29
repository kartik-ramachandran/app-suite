using System.Text.RegularExpressions;

namespace JobHunt.Api.Features;

/// <summary>One thing in the tailored CV that the original CV doesn't support.</summary>
/// <param name="Kind">"name" (an employer, school or other proper name), "date" or "number".</param>
public sealed record ClaimFlag(string Kind, string Text, string Message);

/// <summary>
/// Our own check of a tailored CV against the original, independent of what the
/// model says about itself. The prompt forbids inventing employers, dates and
/// numbers; this catches the times it does anyway. It is deliberately simple and
/// errs towards flagging: a false alarm costs a glance, an invented employer on a
/// CV someone sends costs far more.
/// </summary>
public static partial class ClaimChecker
{
    private static readonly string[] Months =
        ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    private static readonly Dictionary<string, string> NumberWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["one"] = "1", ["two"] = "2", ["three"] = "3", ["four"] = "4", ["five"] = "5", ["six"] = "6", ["seven"] = "7",
        ["eight"] = "8", ["nine"] = "9", ["ten"] = "10", ["eleven"] = "11", ["twelve"] = "12", ["thirteen"] = "13",
        ["fourteen"] = "14", ["fifteen"] = "15", ["sixteen"] = "16", ["seventeen"] = "17", ["eighteen"] = "18",
        ["nineteen"] = "19", ["twenty"] = "20", ["thirty"] = "30", ["forty"] = "40", ["fifty"] = "50",
        ["sixty"] = "60", ["seventy"] = "70", ["eighty"] = "80", ["ninety"] = "90", ["hundred"] = "100",
    };

    /// <summary>Capitalised words that are never names on their own.</summary>
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "i", "a", "an", "the", "and", "of", "for", "at", "with", "in", "on", "to", "my", "our",
        "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december",
        "jan", "feb", "mar", "apr", "jun", "jul", "aug", "sep", "sept", "oct", "nov", "dec",
        "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday",
        "present", "current", "now", "today", "experience", "education", "skills", "summary", "profile", "projects",
        "certifications", "references", "languages", "interests", "achievements", "professional", "work", "history",
        "employment", "contact", "objective", "key", "core", "technical", "selected", "career", "highlights",
        // Company-form suffixes: "Acme Corp" and "Acme Corporation" are the same employer.
        "inc", "ltd", "llc", "llp", "corp", "corporation", "company", "co", "limited", "group", "plc", "pty", "gmbh", "ag", "sa", "bv",
    };

    [GeneratedRegex(@"\b(?<m>jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?,?\s+(?<y>(?:19|20)\d{2})\b", RegexOptions.IgnoreCase)]
    private static partial Regex MonthYear();

    [GeneratedRegex(@"\b(?<mm>0?[1-9]|1[0-2])[/.](?<y>(?:19|20)\d{2})\b")]
    private static partial Regex NumericMonthYear();

    [GeneratedRegex(@"\b(?<y>(?:19|20)\d{2})-(?<mm>0[1-9]|1[0-2])\b")]
    private static partial Regex IsoMonthYear();

    [GeneratedRegex(@"\b(?:19[5-9]\d|20[0-4]\d)\b")]
    private static partial Regex Year();

    [GeneratedRegex(@"\d+(?:[.,]\d+)*")]
    private static partial Regex Number();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Word();

    [GeneratedRegex(@"\b(?:at|for|with|joined|from|by)\s+(?<p>\p{Lu}[\p{L}\p{N}&'.-]*(?:\s+(?:&|of|and|\p{Lu}[\p{L}\p{N}&'.-]*))*)")]
    private static partial Regex CuedName();

    [GeneratedRegex(@"\p{Lu}[\p{L}\p{N}&'.-]*(?:\s+(?:&|of|and|\p{Lu}[\p{L}\p{N}&'.-]*))*")]
    private static partial Regex CapitalisedPhrase();

    [GeneratedRegex(@"\b(?:one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety|hundred)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumberWord();

    public static IReadOnlyList<ClaimFlag> Check(string original, string tailored)
    {
        var flags = new List<ClaimFlag>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Flag(string kind, string text, string message)
        {
            if (seen.Add(kind + "|" + text)) flags.Add(new ClaimFlag(kind, text, message));
        }

        var source = NumberWord().Replace(original ?? "", m => NumberWords[m.Value]);
        var output = NumberWord().Replace(tailored ?? "", m => NumberWords[m.Value]);

        // ── Dates: month + year first, then bare years in what is left ──
        var (sourcePairs, sourceYears) = Dates(source);
        var remaining = output;
        foreach (var (match, year, month) in MonthYears(output))
        {
            if (!sourcePairs.Contains((year, month)) && !(month == 0 && sourceYears.Contains(year)))
                Flag("date", match, sourceYears.Contains(year)
                    ? $"“{match}” — your original CV gives {year} but not this month."
                    : $"“{match}” — {year} doesn't appear in your original CV.");
            remaining = remaining.Replace(match, " ", StringComparison.Ordinal);
        }
        foreach (Match y in Year().Matches(remaining))
        {
            if (!sourceYears.Contains(int.Parse(y.Value)))
                Flag("date", y.Value, $"“{y.Value}” doesn't appear in your original CV.");
            remaining = remaining.Replace(y.Value, " ", StringComparison.Ordinal);
        }

        // ── Numbers ──
        var sourceNumbers = Number().Matches(source).Select(m => NormaliseNumber(m.Value)).ToHashSet();
        foreach (Match n in Number().Matches(remaining))
        {
            var value = NormaliseNumber(n.Value);
            if (!sourceNumbers.Contains(value))
                Flag("number", n.Value, $"“{n.Value}” doesn't appear in your original CV.");
        }

        // ── Names: employers, schools, products ──
        var sourceWords = Word().Matches(source).Select(m => m.Value.ToLowerInvariant()).ToHashSet();
        foreach (var phrase in NameCandidates(output))
        {
            var unknown = Word().Matches(phrase)
                .Select(m => m.Value)
                .Where(w => w.Length >= 2 && !Common.Contains(w) && !w.All(char.IsDigit))
                .Where(w => !sourceWords.Contains(w.ToLowerInvariant()) && !sourceWords.Contains(Singular(w.ToLowerInvariant())))
                .ToList();
            if (unknown.Count > 0)
                Flag("name", phrase, $"“{phrase}” isn't in your original CV.");
        }
        return flags;
    }

    private static string Singular(string w) => w.EndsWith('s') && w.Length > 3 ? w[..^1] : w;

    private static string NormaliseNumber(string s)
    {
        var t = s.Replace(",", "", StringComparison.Ordinal);
        if (t.Contains('.')) t = t.TrimEnd('0').TrimEnd('.');
        return t.Length == 0 ? "0" : t;
    }

    /// <summary>Month-year mentions as (text, year, month 1-12).</summary>
    private static IEnumerable<(string Text, int Year, int Month)> MonthYears(string text)
    {
        foreach (Match m in MonthYear().Matches(text))
            yield return (m.Value, int.Parse(m.Groups["y"].Value), Array.IndexOf(Months, m.Groups["m"].Value.ToLowerInvariant()[..3]) + 1);
        foreach (Match m in NumericMonthYear().Matches(text))
            yield return (m.Value, int.Parse(m.Groups["y"].Value), int.Parse(m.Groups["mm"].Value));
        foreach (Match m in IsoMonthYear().Matches(text))
            yield return (m.Value, int.Parse(m.Groups["y"].Value), int.Parse(m.Groups["mm"].Value));
    }

    private static (HashSet<(int, int)> Pairs, HashSet<int> Years) Dates(string text)
    {
        var pairs = MonthYears(text).Select(d => (d.Year, d.Month)).ToHashSet();
        var years = Year().Matches(text).Select(m => int.Parse(m.Value)).ToHashSet();
        foreach (var (y, _) in pairs) years.Add(y);
        return (pairs, years);
    }

    /// <summary>
    /// Proper-name phrases: anything after "at / for / with / joined …", and on
    /// each line the capitalised phrases that aren't just the first word of a
    /// sentence ("Led a team…") — unless they head a "Company — Role" style line.
    /// </summary>
    private static IEnumerable<string> NameCandidates(string text)
    {
        foreach (Match m in CuedName().Matches(text))
            yield return m.Groups["p"].Value.Trim().TrimEnd('.', ',');

        foreach (var line in text.Split('\n'))
        {
            foreach (Match m in CapitalisedPhrase().Matches(line))
            {
                var phrase = m.Value.Trim().TrimEnd('.', ',');
                var before = line[..m.Index].TrimEnd();
                var sentenceStart = before.Length == 0 || ".!?•-*:;(–—|".Contains(before[^1]);
                if (sentenceStart)
                {
                    var words = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(w => char.IsUpper(w[0]));
                    var after = line[(m.Index + m.Length)..].TrimStart();
                    var headsALine = after.Length > 0 && ",|—–(".Contains(after[0]);
                    if (words < 2 && !headsALine) continue;
                }
                yield return phrase;
            }
        }
    }
}
