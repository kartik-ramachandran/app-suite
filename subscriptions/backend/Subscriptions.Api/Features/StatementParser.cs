using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Subscriptions.Api.Services;

namespace Subscriptions.Api.Features;

/// <summary>One line of a bank statement. <see cref="Amount"/> is always positive; <see cref="IsSpending"/> says which way it went.</summary>
public sealed record StatementTransaction(DateTime Date, string Description, decimal Amount, string Currency, bool IsSpending);

/// <summary>Which column holds what. Column indexes are zero-based; null means "not in this file".</summary>
public sealed class ColumnMapping
{
    public int HeaderRow { get; set; } = 0;           // -1 when the file has no header row
    public int? Date { get; set; }
    public int? Description { get; set; }
    public int? Amount { get; set; }
    public int? Debit { get; set; }
    public int? Credit { get; set; }
    public int? Currency { get; set; }
    public int? Type { get; set; }                     // a DR/CR or Debit/Credit column
    public string? DateOrder { get; set; }             // "dmy" | "mdy" (ISO and month names parse either way)
    public string? SpendingSign { get; set; }          // "negative" | "positive" (single amount column only)
    public string? DefaultCurrency { get; set; }
}

public sealed record StatementAnalysis(
    IReadOnlyList<string> Headers,
    IReadOnlyList<string[]> Preview,
    ColumnMapping Mapping,
    bool NeedsMapping,
    IReadOnlyList<string> Issues,
    IReadOnlyList<StatementTransaction> Transactions,
    int SkippedRows);

/// <summary>
/// Reads a bank statement export into transactions. Every bank formats these
/// differently (column names, a preamble before the header, dd/mm or mm/dd,
/// one signed amount column or separate debit and credit, thousands
/// separators, "12.00 DR"), so everything is detected from the data and the
/// caller is told when the guess is shaky. Nothing here is stored.
/// </summary>
public static class StatementParser
{
    public const int MaxRows = 50_000;

    /// <summary>The file as rows of cells, header row included. XLSX and PDF go through the readers Prism uses.</summary>
    public static List<string[]> ReadRecords(byte[] bytes, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        StatementReaders.Table? table = ext switch
        {
            ".xlsx" => StatementReaders.ParseXlsx(new MemoryStream(bytes), MaxRows),
            ".pdf" => StatementReaders.ParsePdf(bytes, MaxRows),
            ".csv" or ".txt" or "" => null,
            _ => throw new UserFacingException("Upload a CSV, XLSX or PDF statement."),
        };
        if (table == null) return ReadCsv(DecodeText(bytes));
        var records = new List<string[]>(table.Rows.Count + 1) { table.Headers.ToArray() };
        records.AddRange(table.Rows);
        if (records.Count > MaxRows) throw new UserFacingException($"That statement has more than {MaxRows:N0} rows.");
        return records;
    }

    /// <summary>
    /// CSV rows as written, each its own width. (Prism's reader fits every row
    /// to the first one, which would cut a statement down to the width of its
    /// account-summary preamble.)
    /// </summary>
    public static List<string[]> ReadCsv(string text)
    {
        var firstLines = text.Split('\n', 20);
        var delimiter = new[] { ',', ';', '\t', '|' }
            .OrderByDescending(d => firstLines.Sum(l => l.Count(ch => ch == d))).First();
        var records = new List<string[]>();
        var record = new List<string>();
        var cell = new StringBuilder();
        var inQuotes = false;
        void EndRecord()
        {
            record.Add(cell.ToString()); cell.Clear();
            if (record.Any(c => c.Trim().Length > 0)) records.Add(record.ToArray());
            record.Clear();
            if (records.Count > MaxRows) throw new UserFacingException($"That statement has more than {MaxRows:N0} rows.");
        }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else inQuotes = false; }
                else cell.Append(c);
            }
            else if (c == '"' && cell.ToString().Trim().Length == 0) { cell.Clear(); inQuotes = true; }
            else if (c == delimiter) { record.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') EndRecord();
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || record.Count > 0) EndRecord();
        return records;
    }

    private static string DecodeText(byte[] bytes)
    {
        var text = Encoding.UTF8.GetString(bytes);
        return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
    }

    // ── Analysis ────────────────────────────────────────────────────────────

    private static readonly string[] DateWords = { "transaction date", "date", "posted", "booking", "value date" };
    private static readonly string[] DescriptionWords = { "description", "details", "narrative", "payee", "merchant", "transaction", "memo", "particulars", "name", "reference" };
    private static readonly string[] AmountWords = { "amount", "value", "amt" };
    private static readonly string[] DebitWords = { "debit", "withdrawal", "money out", "paid out", "spent", "out" };
    private static readonly string[] CreditWords = { "credit", "deposit", "money in", "paid in", "received", "in" };
    private static readonly string[] CurrencyWords = { "currency", "ccy" };
    private static readonly string[] TypeWords = { "type", "dr/cr", "cr/dr", "debit/credit", "credit/debit" };

    public static StatementAnalysis Analyze(IReadOnlyList<string[]> records, ColumnMapping? given = null, string? defaultCurrency = null)
    {
        var issues = new List<string>();
        var mapping = given != null ? Clone(given) : Detect(records, issues);
        var unsure = given == null && issues.Count > 0;
        mapping.DefaultCurrency = NormaliseCurrency(mapping.DefaultCurrency) ?? NormaliseCurrency(defaultCurrency) ?? "USD";

        var width = records.Count == 0 ? 0 : records.Max(r => r.Length);
        var headers = mapping.HeaderRow >= 0 && mapping.HeaderRow < records.Count
            ? Enumerable.Range(0, width).Select(i => i < records[mapping.HeaderRow].Length && records[mapping.HeaderRow][i].Trim().Length > 0 ? records[mapping.HeaderRow][i].Trim() : $"Column {i + 1}").ToList()
            : Enumerable.Range(0, width).Select(i => $"Column {i + 1}").ToList();
        var body = records.Skip(mapping.HeaderRow + 1).ToList();
        var preview = body.Take(8).ToList();

        if (mapping.Date == null || mapping.Description == null || (mapping.Amount == null && mapping.Debit == null))
        {
            if (given == null) issues.Add("Could not tell which columns hold the date, description and amount.");
            return new StatementAnalysis(headers, preview, mapping, true, issues, Array.Empty<StatementTransaction>(), body.Count);
        }

        if (given == null)
        {
            var dates = body.Select(r => Cell(r, mapping.Date)).Where(s => s.Length > 0).ToList();
            var (order, dateSure) = DetectDateOrder(dates);
            mapping.DateOrder = order;
            if (!dateSure) { issues.Add("The dates could be day/month or month/day. Check the date order."); unsure = true; }

            if (mapping.Amount != null && mapping.Type == null && mapping.Debit == null)
            {
                var (sign, signSure) = DetectSpendingSign(body.Select(r => Cell(r, mapping.Amount)));
                mapping.SpendingSign = sign;
                if (!signSure) { issues.Add("Could not tell whether spending is shown as negative or positive amounts."); unsure = true; }
            }
        }
        mapping.DateOrder ??= "dmy";
        mapping.SpendingSign ??= "negative";

        var transactions = new List<StatementTransaction>();
        var skipped = 0;
        foreach (var row in body)
        {
            var t = ToTransaction(row, mapping);
            if (t == null) skipped++;
            else transactions.Add(t);
        }
        if (transactions.Count == 0)
        {
            issues.Add("No transactions could be read with these columns.");
            unsure = true;
        }
        return new StatementAnalysis(headers, preview, mapping, unsure, issues, transactions, skipped);
    }

    private static ColumnMapping Clone(ColumnMapping m) => new()
    {
        HeaderRow = m.HeaderRow, Date = m.Date, Description = m.Description, Amount = m.Amount, Debit = m.Debit,
        Credit = m.Credit, Currency = m.Currency, Type = m.Type, DateOrder = m.DateOrder is "mdy" ? "mdy" : m.DateOrder is "dmy" ? "dmy" : null,
        SpendingSign = m.SpendingSign is "positive" ? "positive" : m.SpendingSign is "negative" ? "negative" : null,
        DefaultCurrency = m.DefaultCurrency,
    };

    private static string Cell(string[] row, int? index) =>
        index is int i && i >= 0 && i < row.Length ? (row[i] ?? string.Empty).Trim() : string.Empty;

    private static StatementTransaction? ToTransaction(string[] row, ColumnMapping m)
    {
        var date = ParseDate(Cell(row, m.Date), m.DateOrder ?? "dmy");
        if (date == null) return null;
        var description = Regex.Replace(Cell(row, m.Description), @"\s+", " ");
        if (description.Length == 0) return null;
        if (description.Length > 300) description = description[..300];

        decimal amount; bool spending; string? hint = null;
        if (m.Debit != null || m.Credit != null)
        {
            var debitOk = TryParseAmount(Cell(row, m.Debit), out var debit, out var h1, out _);
            var creditOk = TryParseAmount(Cell(row, m.Credit), out var credit, out var h2, out _);
            hint = h1 ?? h2;
            if (debitOk && debit != 0) { amount = Math.Abs(debit); spending = true; }
            else if (creditOk && credit != 0) { amount = Math.Abs(credit); spending = false; }
            else if (m.Amount != null && TryParseAmount(Cell(row, m.Amount), out var a, out hint, out var marker))
            {
                amount = Math.Abs(a);
                spending = marker ?? (m.SpendingSign == "positive" ? a > 0 : a < 0);
            }
            else return null;
        }
        else
        {
            if (!TryParseAmount(Cell(row, m.Amount), out var a, out hint, out var marker) || a == 0) return null;
            amount = Math.Abs(a);
            var type = Cell(row, m.Type).ToUpperInvariant();
            if (type.StartsWith("D") || type.Contains("DEBIT") || type is "WITHDRAWAL" or "PAYMENT" or "OUT") spending = true;
            else if (type.StartsWith("C") || type.Contains("CREDIT") || type is "DEPOSIT" or "IN") spending = false;
            else spending = marker ?? (m.SpendingSign == "positive" ? a > 0 : a < 0);
        }
        if (amount == 0) return null;

        var currency = NormaliseCurrency(Cell(row, m.Currency), m.DefaultCurrency) ?? NormaliseCurrency(hint, m.DefaultCurrency) ?? m.DefaultCurrency ?? "USD";
        return new StatementTransaction(date.Value, description, Math.Round(amount, 2), currency, spending);
    }

    // ── Column detection ────────────────────────────────────────────────────

    private static ColumnMapping Detect(IReadOnlyList<string[]> records, List<string> issues)
    {
        var m = new ColumnMapping();
        // A header is the first of the opening rows naming two or more known
        // columns. Many banks put an account summary above it.
        var headerRow = -1;
        for (var i = 0; i < Math.Min(records.Count, 15) && headerRow < 0; i++)
        {
            var hits = records[i].Count(c => IsHeaderWord(c));
            if (hits >= 2 && !records[i].Any(c => ParseDate(c, "dmy") != null)) headerRow = i;
        }
        m.HeaderRow = headerRow;

        // Unknown column names: still a header if the first row is all words.
        var plainHeader = headerRow < 0 && records.Count > 1 && records[0].Any(c => (c ?? "").Trim().Length > 0)
            && records[0].All(c => ParseDate(c, "dmy") == null && ParseDate(c, "mdy") == null && !TryParseAmount(c, out _, out _, out _));
        if (plainHeader) m.HeaderRow = 0;

        if (headerRow >= 0)
        {
            var h = records[headerRow].Select(c => (c ?? string.Empty).Trim().ToLowerInvariant()).ToArray();
            var used = new HashSet<int>();
            int? Find(string[] words, Func<int, bool>? accept = null)
            {
                foreach (var w in words)
                    for (var i = 0; i < h.Length; i++)
                        if (!used.Contains(i) && Matches(h[i], w) && (accept == null || accept(i))) { used.Add(i); return i; }
                return null;
            }
            var body = records.Skip(headerRow + 1).Take(200).ToList();
            bool MostlyTypeMarkers(int col)
            {
                var vals = body.Select(r => Cell(r, col).ToUpperInvariant()).Where(v => v.Length > 0).ToList();
                return vals.Count > 0 && vals.Count(v => v is "D" or "C" or "DR" or "CR" or "DEBIT" or "CREDIT") >= vals.Count * 0.8;
            }
            bool MostlyNumbers(int col)
            {
                var vals = body.Select(r => Cell(r, col)).Where(v => v.Length > 0).ToList();
                return vals.Count > 0 && vals.Count(v => TryParseAmount(v, out _, out _, out _)) >= vals.Count * 0.8;
            }
            m.Type = Find(TypeWords, MostlyTypeMarkers);
            m.Date = Find(DateWords, i => !h[i].Contains("time") || h[i].Contains("date"));
            m.Debit = Find(DebitWords, i => !h[i].Contains("credit") && MostlyNumbersOrBlank(body, i));
            m.Credit = Find(CreditWords, i => !h[i].Contains("debit") && MostlyNumbersOrBlank(body, i));
            m.Amount = Find(AmountWords, i => !h[i].Contains("balance") && MostlyNumbers(i));
            if (m.Debit != null && m.Credit == null && m.Amount == null) { m.Amount = m.Debit; m.Debit = null; }
            if (m.Amount != null && (m.Debit == null) != (m.Credit == null)) { if (m.Debit != null) used.Remove(m.Debit.Value); if (m.Credit != null) used.Remove(m.Credit.Value); m.Debit = null; m.Credit = null; }
            m.Currency = Find(CurrencyWords);
            m.Description = Find(DescriptionWords, i => !MostlyNumbers(i));
            m.Description ??= LongestTextColumn(body, used);
        }
        else
        {
            // No header (some banks export bare rows) or unfamiliar names: infer from the values.
            var body = records.Skip(m.HeaderRow + 1).Take(200).ToList();
            var width = body.Count == 0 ? 0 : body.Max(r => r.Length);
            var used = new HashSet<int>();
            for (var c = 0; c < width && m.Date == null; c++)
            {
                var vals = body.Select(r => Cell(r, c)).Where(v => v.Length > 0).ToList();
                if (vals.Count > 0 && vals.Count(v => ParseDate(v, "dmy") != null || ParseDate(v, "mdy") != null) >= vals.Count * 0.8) { m.Date = c; used.Add(c); }
            }
            for (var c = 0; c < width && m.Amount == null; c++)
                if (!used.Contains(c) && MostlyNumbersOrBlank(body, c) && body.Any(r => Cell(r, c).Length > 0)) { m.Amount = c; used.Add(c); }
            m.Description = LongestTextColumn(body, used);
            if (m.Date != null && m.Amount != null && m.Description != null)
                issues.Add(plainHeader ? "The column names weren't familiar, so the columns were guessed from their values."
                                       : "This file has no header row, so the columns were guessed from their values.");
        }
        return m;
    }

    private static bool MostlyNumbersOrBlank(List<string[]> body, int col)
    {
        var vals = body.Select(r => Cell(r, col)).Where(v => v.Length > 0).ToList();
        return vals.Count(v => TryParseAmount(v, out _, out _, out _)) >= vals.Count * 0.8;
    }

    private static int? LongestTextColumn(List<string[]> body, HashSet<int> used)
    {
        var width = body.Count == 0 ? 0 : body.Max(r => r.Length);
        int? best = null; double bestLen = 0;
        for (var c = 0; c < width; c++)
        {
            if (used.Contains(c)) continue;
            var vals = body.Select(r => Cell(r, c)).Where(v => v.Length > 0).ToList();
            if (vals.Count == 0 || vals.Count(v => TryParseAmount(v, out _, out _, out _) || ParseDate(v, "dmy") != null) > vals.Count / 2) continue;
            var avg = vals.Average(v => v.Length);
            if (avg > bestLen) { bestLen = avg; best = c; }
        }
        return best;
    }

    private static bool Matches(string header, string word) =>
        word.Length <= 3 ? Regex.IsMatch(header, $@"(^|[^a-z]){Regex.Escape(word)}([^a-z]|$)") : header.Contains(word);

    private static bool IsHeaderWord(string? cell)
    {
        var c = (cell ?? string.Empty).Trim().ToLowerInvariant();
        if (c.Length == 0 || c.Length > 40) return false;
        return DateWords.Concat(DescriptionWords).Concat(AmountWords).Concat(DebitWords).Concat(CreditWords).Concat(CurrencyWords).Concat(TypeWords).Concat(new[] { "balance" })
            .Any(w => Matches(c, w));
    }

    // ── Dates ───────────────────────────────────────────────────────────────

    private static readonly string[] MonthNames = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };

    /// <summary>
    /// Day/month or month/day: whichever reads every row; when both do (no day
    /// above 12), whichever keeps the statement in date order. Unsure only
    /// when even that can't separate them.
    /// </summary>
    public static (string Order, bool Sure) DetectDateOrder(IReadOnlyList<string> values)
    {
        int Ok(string order) => values.Count(v => ParseDate(v, order) != null);
        var dmy = Ok("dmy"); var mdy = Ok("mdy");
        if (dmy != mdy) return (dmy > mdy ? "dmy" : "mdy", true);
        var ambiguous = values.Any(v => { var a = ParseDate(v, "dmy"); var b = ParseDate(v, "mdy"); return a != null && b != null && a != b; });
        if (!ambiguous) return ("dmy", true);
        int Disorder(string order)
        {
            var seq = values.Select(v => ParseDate(v, order)).Where(d => d != null).Select(d => d!.Value).ToList();
            int up = 0, down = 0;
            for (var i = 1; i < seq.Count; i++) { if (seq[i] > seq[i - 1]) up++; else if (seq[i] < seq[i - 1]) down++; }
            return Math.Min(up, down);
        }
        var dd = Disorder("dmy"); var md = Disorder("mdy");
        if (dd != md) return (dd < md ? "dmy" : "mdy", true);
        return ("dmy", false);
    }

    /// <summary>A statement date, or null. <paramref name="order"/> only matters for all-numeric dates like 03/04/2025.</summary>
    public static DateTime? ParseDate(string? raw, string order)
    {
        var s = (raw ?? string.Empty).Trim();
        if (s.Length == 0 || s.Length > 40) return null;
        // Drop a time part: "2025-03-04 10:22", "04/03/2025 10:22:01", ISO "T".
        s = Regex.Replace(s, @"[T\s]+\d{1,2}:\d{2}(:\d{2}(\.\d+)?)?\s*(AM|PM|am|pm)?\s*(Z|[+-]\d{2}:?\d{2})?$", "").Trim();

        // Excel serial dates (XLSX cells hold numbers).
        if (Regex.IsMatch(s, @"^\d{5}(\.\d+)?$") && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 20000 and < 80000)
            return DateTime.FromOADate(Math.Floor(serial));

        var iso = Regex.Match(s, @"^(\d{4})[-/.](\d{1,2})[-/.](\d{1,2})$");
        if (iso.Success) return Make(int.Parse(iso.Groups[1].Value), int.Parse(iso.Groups[2].Value), int.Parse(iso.Groups[3].Value));
        var compact = Regex.Match(s, @"^(\d{4})(\d{2})(\d{2})$");
        if (compact.Success) return Make(int.Parse(compact.Groups[1].Value), int.Parse(compact.Groups[2].Value), int.Parse(compact.Groups[3].Value));

        var num = Regex.Match(s, @"^(\d{1,2})[-/.](\d{1,2})[-/.](\d{2}|\d{4})$");
        if (num.Success)
        {
            int a = int.Parse(num.Groups[1].Value), b = int.Parse(num.Groups[2].Value), y = Year(num.Groups[3].Value);
            return order == "mdy" ? Make(y, a, b) : Make(y, b, a);
        }

        // Month names: "4 Mar 2025", "04-Mar-25", "Mar 4, 2025", "4 March 2025".
        var dm = Regex.Match(s, @"^(\d{1,2})[\s\-/.]+([A-Za-z]{3,9})\.?[\s\-/.,]+(\d{2}|\d{4})$");
        if (dm.Success && MonthOf(dm.Groups[2].Value) is int m1) return Make(Year(dm.Groups[3].Value), m1, int.Parse(dm.Groups[1].Value));
        var md = Regex.Match(s, @"^([A-Za-z]{3,9})\.?[\s\-/.]+(\d{1,2})(st|nd|rd|th)?[\s,\-/.]+(\d{2}|\d{4})$");
        if (md.Success && MonthOf(md.Groups[1].Value) is int m2) return Make(Year(md.Groups[4].Value), m2, int.Parse(md.Groups[2].Value));
        return null;
    }

    private static int Year(string y) => y.Length == 2 ? 2000 + int.Parse(y) : int.Parse(y);

    private static int? MonthOf(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Length < 3) return null;
        var i = Array.IndexOf(MonthNames, n[..3]);
        if (i < 0) return null;
        var full = CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(i + 1).ToLowerInvariant();
        return n.Length == 3 || full.StartsWith(n) || n == "sept" ? i + 1 : null;
    }

    private static DateTime? Make(int y, int m, int d) =>
        y is >= 1990 and <= 2100 && m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, m) ? new DateTime(y, m, d) : null;

    // ── Amounts ─────────────────────────────────────────────────────────────

    /// <summary>
    /// "1,234.56", "-12.00", "(12.00)", "12.00-", "12.00 DR", "£9.99", "NZ$15.99",
    /// "1.234,56". <paramref name="debitMarker"/> is true/false when the cell
    /// itself says DR/CR.
    /// </summary>
    public static bool TryParseAmount(string? raw, out decimal value, out string? currencyHint, out bool? debitMarker)
    {
        value = 0; currencyHint = null; debitMarker = null;
        var s = (raw ?? string.Empty).Trim().Replace('\u00A0', ' ').Replace('\u2212', '-');
        if (s.Length == 0 || s.Length > 40) return false;

        var neg = false;
        var dr = Regex.Match(s, @"\s*\b(DR|CR|Dr|Cr|D|C)\.?$");
        if (dr.Success && dr.Index > 0) { debitMarker = dr.Groups[1].Value.StartsWith("D", StringComparison.OrdinalIgnoreCase); s = s[..dr.Index].Trim(); }
        if (s.StartsWith('(') && s.EndsWith(')')) { neg = true; s = s[1..^1].Trim(); }
        if (s.EndsWith('-')) { neg = true; s = s[..^1].Trim(); }
        if (s.StartsWith('-')) { neg = !neg; s = s[1..].Trim(); }
        else if (s.StartsWith('+')) s = s[1..].Trim();

        var cur = Regex.Match(s, @"^([A-Z]{3}|[A-Z]{1,2}\$|[$£€¥₹])\s*");
        if (cur.Success) { currencyHint = cur.Groups[1].Value; s = s[cur.Length..]; }
        var curEnd = Regex.Match(s, @"\s*([A-Z]{3}|[$£€¥₹])$");
        if (curEnd.Success) { currencyHint ??= curEnd.Groups[1].Value; s = s[..curEnd.Index]; }
        if (s.StartsWith('-')) { neg = !neg; s = s[1..]; }
        s = s.Replace(" ", "").Replace("'", "");
        if (!Regex.IsMatch(s, @"^\d[\d,.]*$")) return false;

        int lastComma = s.LastIndexOf(','), lastDot = s.LastIndexOf('.');
        string normal;
        if (lastComma >= 0 && lastDot >= 0)
            normal = lastComma > lastDot ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        else if (lastComma >= 0)
            normal = Regex.IsMatch(s, @"^\d{1,3}(,\d{3})+$") ? s.Replace(",", "") : Regex.IsMatch(s, @"^\d+,\d{1,2}$") ? s.Replace(',', '.') : "";
        else
            normal = Regex.IsMatch(s, @"^\d{1,3}(\.\d{3}){2,}$") ? s.Replace(".", "") : s;
        if (!decimal.TryParse(normal, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) return false;
        value = neg ? -v : v;
        return true;
    }

    /// <summary>
    /// A single signed amount column: spending is whichever sign is more
    /// common (bank accounts show debits negative, card statements positive).
    /// Unsure when the two are close to even.
    /// </summary>
    public static (string Sign, bool Sure) DetectSpendingSign(IEnumerable<string> values)
    {
        int neg = 0, pos = 0;
        foreach (var v in values)
        {
            if (!TryParseAmount(v, out var a, out _, out var marker) || a == 0) continue;
            if (marker != null) continue;
            if (a < 0) neg++; else pos++;
        }
        if (neg == 0 && pos == 0) return ("negative", true);
        if (neg == 0) return ("positive", true);
        if (pos == 0) return ("negative", true);
        var sign = neg >= pos ? "negative" : "positive";
        var ratio = (double)Math.Min(neg, pos) / Math.Max(neg, pos);
        return (sign, ratio < 0.67);
    }

    private static readonly Dictionary<string, string> Symbols = new()
    {
        ["£"] = "GBP", ["€"] = "EUR", ["¥"] = "JPY", ["₹"] = "INR", ["NZ$"] = "NZD", ["A$"] = "AUD", ["AU$"] = "AUD",
        ["US$"] = "USD", ["C$"] = "CAD", ["CA$"] = "CAD", ["S$"] = "SGD", ["HK$"] = "HKD",
    };

    /// <summary>A three-letter code for a code or symbol, or null. A bare "$" takes the default when that is a dollar.</summary>
    public static string? NormaliseCurrency(string? raw, string? fallback = null)
    {
        var s = (raw ?? string.Empty).Trim().ToUpperInvariant();
        if (s.Length == 0) return null;
        if (Symbols.TryGetValue(s, out var code)) return code;
        if (s == "$") return fallback != null && fallback.EndsWith("D", StringComparison.Ordinal) ? fallback : "USD";
        return Regex.IsMatch(s, "^[A-Z]{3}$") ? s : null;
    }
}
