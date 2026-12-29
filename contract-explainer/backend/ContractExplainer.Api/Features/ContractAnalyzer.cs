using System.Globalization;
using System.Text.Json;
using ContractExplainer.Api.Services;

namespace ContractExplainer.Api.Features;

/// <summary>
/// Plain-language analysis of a contract: each piece analysed separately
/// (see <see cref="ContractChunker"/>), merged, every quote checked against the
/// text, and notice deadlines computed from the terms by us, not the model.
/// </summary>
public sealed class ContractAnalyzer
{
    /// <summary>~6k tokens of contract per call, leaving room for the instructions and the answer in any provider's context.</summary>
    public const int ChunkChars = 24_000;
    public const int OverlapChars = 1_500;
    public const int MaxChunks = 12;

    private readonly AiClient _ai;
    private readonly ILogger<ContractAnalyzer> _logger;

    public ContractAnalyzer(AiClient ai, ILogger<ContractAnalyzer> logger)
    {
        _ai = ai;
        _logger = logger;
    }

    internal static string SystemPrompt(DateTime today) => $$"""
        You explain contracts in plain language to the person who has to sign or live with them. Today is {{today:yyyy-MM-dd}}.
        You may be given one part of a longer contract; analyse only what is in front of you.

        Rules:
        - Every "quote" must be copied EXACTLY, word for word, from the contract text (a short phrase or sentence, under 300 characters). Never paraphrase inside a quote. Leave it empty if there is nothing to quote.
        - Dates as yyyy-MM-dd, only when the text states them (or they follow directly, e.g. a start date plus a stated term). Otherwise leave "date" empty.
        - Notice periods: give the amount and unit exactly as written, and whether the notice is before the end of the term or before a renewal. Do not compute deadlines yourself.
        - "questions": things the person should ask about or push back on — unusual, one-sided, vague or costly terms — each with the reason.
        - This is an explanation, not legal advice. Don't tell the person what to do; explain what the text says.

        Return ONLY JSON, no fences:
        {"summary":"plain-language summary, under 150 words","contractType":"e.g. residential lease, employment contract, gym membership",
         "parties":[{"name":"","role":"e.g. landlord"}],
         "termMonths":12,
         "keyTerms":[{"category":"price|term|renewal|autoRenewal|notice|termination|deposit|penalty|liability|other","title":"short label","explanation":"what it means in plain words, including how the price changes","quote":""}],
         "keyDates":[{"label":"","kind":"start|end|renewal|payment|other","date":"yyyy-MM-dd or empty","quote":""}],
         "noticePeriods":[{"label":"what the notice is for","amount":30,"unit":"days|business days|weeks|months","before":"end|renewal","quote":""}],
         "obligations":[{"party":"","items":[{"text":"","quote":""}]}],
         "questions":[{"question":"","reason":"","quote":""}]}
        """;

    private const string MergeSystem = """
        You are given plain-language summaries of consecutive parts of one contract. Write one plain-language summary of the whole contract, under 180 words.
        Use only what the summaries say. Return only the summary text.
        """;

    /// <summary>The analysis, or null when no AI provider is set up. A provider failure throws <see cref="UserFacingException"/>.</summary>
    public async Task<ContractAnalysis?> AnalyseAsync(string text, CancellationToken ct)
    {
        if (!_ai.IsAvailable) return null;

        var chunks = ContractChunker.Chunk(text, ChunkChars, OverlapChars);
        var truncated = chunks.Count > MaxChunks;
        if (truncated) chunks = chunks.Take(MaxChunks).ToList();

        var today = DateTime.UtcNow.Date;
        var replies = new List<ChunkReply>();
        for (var i = 0; i < chunks.Count; i++)
        {
            var label = chunks.Count == 1 ? "THE CONTRACT" : $"PART {i + 1} OF {chunks.Count} OF THE CONTRACT";
            var result = await _ai.CompleteAsync(SystemPrompt(today), $"{label}:\n<<<\n{chunks[i]}\n>>>", 3000, ct);
            if (LlmJson.TryParse<ChunkReply>(result, out var reply)) replies.Add(reply);
            else _logger.LogWarning("Contract part {Part} of {Count}: the reply wasn't valid JSON", i + 1, chunks.Count);
        }
        if (replies.Count == 0) throw new UserFacingException("The AI's answer couldn't be read. Try again.");

        string? merged = null;
        if (replies.Count > 1)
        {
            var parts = string.Join("\n\n", replies.Select((r, i) => $"Part {i + 1}: {r.Summary}"));
            merged = (await _ai.CompleteAsync(MergeSystem, parts, 600, ct)).Trim();
        }
        var analysis = Build(text, replies, merged, today);
        analysis.Chunks = chunks.Count;
        analysis.Truncated = truncated;
        return analysis;
    }

    private static string Cap(string? s, int max) { var t = (s ?? "").Trim(); return t.Length > max ? t[..max] : t; }

    private static DateTime? Day(string? s) =>
        DateTime.TryParseExact(s?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static readonly string[] Categories = ["price", "term", "renewal", "autoRenewal", "notice", "termination", "deposit", "penalty", "liability", "other"];
    private static readonly string[] DateKinds = ["start", "end", "renewal", "payment", "notice", "other"];

    /// <summary>Merge the parts' answers, verify every quote against <paramref name="text"/>, and compute notice deadlines.</summary>
    public static ContractAnalysis Build(string text, IReadOnlyList<ChunkReply> replies, string? mergedSummary, DateTime today)
    {
        var a = new ContractAnalysis();
        var unverified = 0;
        Quote? Q(string? quote)
        {
            if (string.IsNullOrWhiteSpace(quote)) return null;
            var span = QuoteLocator.Locate(text, quote);
            if (span is null) unverified++;
            return new Quote { Text = Cap(quote, 400), Verified = span is not null, Start = span?.Start, End = span?.End };
        }
        static string K(string s) => s.Trim().ToLowerInvariant();

        a.Summary = Cap(mergedSummary ?? replies.FirstOrDefault()?.Summary, 2000);
        a.ContractType = Cap(replies.Select(r => r.ContractType).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)), 120);

        foreach (var r in replies)
        {
            foreach (var p in r.Parties.Where(p => !string.IsNullOrWhiteSpace(p.Name)))
                if (!a.Parties.Any(x => K(x.Name) == K(p.Name))) a.Parties.Add(new PartyReply { Name = Cap(p.Name, 200), Role = Cap(p.Role, 100) });

            foreach (var t in r.KeyTerms.Where(t => !string.IsNullOrWhiteSpace(t.Title) || !string.IsNullOrWhiteSpace(t.Explanation)))
            {
                if (a.KeyTerms.Any(x => K(x.Title) == K(t.Title) && K(x.Explanation) == K(t.Explanation))) continue;
                var category = Categories.FirstOrDefault(c => c.Equals(t.Category, StringComparison.OrdinalIgnoreCase)) ?? "other";
                a.KeyTerms.Add(new Term { Category = category, Title = Cap(t.Title, 160), Explanation = Cap(t.Explanation, 1200), Quote = Q(t.Quote) });
            }

            foreach (var d in r.KeyDates.Where(d => !string.IsNullOrWhiteSpace(d.Label)))
            {
                var date = Day(d.Date)?.ToString("yyyy-MM-dd");
                if (a.KeyDates.Any(x => K(x.Label) == K(d.Label) && x.Date == date)) continue;
                var kind = DateKinds.FirstOrDefault(k => k.Equals(d.Kind, StringComparison.OrdinalIgnoreCase)) ?? "other";
                a.KeyDates.Add(new KeyDate { Label = Cap(d.Label, 160), Kind = kind, Date = date, Quote = Q(d.Quote) });
            }

            foreach (var o in r.Obligations.Where(o => !string.IsNullOrWhiteSpace(o.Party)))
            {
                var existing = a.Obligations.FirstOrDefault(x => K(x.Party) == K(o.Party));
                if (existing is null) { existing = new Obligation { Party = Cap(o.Party, 120) }; a.Obligations.Add(existing); }
                foreach (var item in o.Items.Where(i => !string.IsNullOrWhiteSpace(i.Text)))
                    if (!existing.Items.Any(x => K(x.Text) == K(item.Text))) existing.Items.Add(new ObligationItem { Text = Cap(item.Text, 600), Quote = Q(item.Quote) });
            }

            foreach (var q in r.Questions.Where(q => !string.IsNullOrWhiteSpace(q.Question)))
                if (!a.Questions.Any(x => K(x.Text) == K(q.Question)))
                    a.Questions.Add(new Question { Text = Cap(q.Question, 400), Reason = Cap(q.Reason, 800), Quote = Q(q.Quote) });
        }

        // The end of the term: stated, or the start plus a stated term.
        var start = a.KeyDates.Where(d => d.Kind == "start").Select(d => Day(d.Date)).FirstOrDefault(d => d is not null);
        var end = a.KeyDates.Where(d => d.Kind == "end").Select(d => Day(d.Date)).FirstOrDefault(d => d is not null);
        var termMonths = replies.Select(r => r.TermMonths).FirstOrDefault(m => m is > 0 and <= 600);
        if (end is null && start is { } s && termMonths is int months)
        {
            end = NoticeDeadlines.TermEnd(s, months);
            a.KeyDates.Add(new KeyDate { Label = "End of the term", Kind = "end", Date = end.Value.ToString("yyyy-MM-dd"), Computed = true, Rule = $"{months} months from the start ({s:yyyy-MM-dd})" });
        }
        var renewal = a.KeyDates.Where(d => d.Kind == "renewal").Select(d => Day(d.Date)).FirstOrDefault(d => d is not null) ?? end;

        foreach (var n in replies.SelectMany(r => r.NoticePeriods))
        {
            if (n.Amount is not int amount) continue;
            var before = n.Before?.Trim().ToLowerInvariant() == "renewal" ? "renewal" : "end";
            var eventDate = before == "renewal" ? renewal : end;
            if (eventDate is null) continue;
            var deadline = NoticeDeadlines.Compute(eventDate.Value, amount, n.Unit);
            if (deadline is null) continue;
            var label = $"Give notice by — {Cap(string.IsNullOrWhiteSpace(n.Label) ? "notice" : n.Label, 140)}";
            var date = deadline.Value.ToString("yyyy-MM-dd");
            if (a.KeyDates.Any(x => x.Kind == "notice" && x.Date == date)) continue;
            a.KeyDates.Add(new KeyDate
            {
                Label = label, Kind = "notice", Date = date, Computed = true,
                Rule = $"{amount} {n.Unit} before the {(before == "renewal" ? "renewal" : "end")} date ({eventDate:yyyy-MM-dd})",
                Quote = Q(n.Quote),
            });
        }

        a.KeyDates = a.KeyDates.OrderBy(d => d.Date ?? "9999").ToList();
        a.UnverifiedQuotes = unverified;
        return a;
    }

    public static string Serialize(ContractAnalysis a) => JsonSerializer.Serialize(a, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    public static ContractAnalysis? Deserialize(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ContractAnalysis>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}
