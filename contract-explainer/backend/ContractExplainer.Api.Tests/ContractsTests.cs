using System.Net;
using System.Text;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using ContractExplainer.Api.Features;
using static ContractExplainer.Api.Tests.Http;

namespace ContractExplainer.Api.Tests;

public class ContractTextTests
{
    [Fact]
    public void Quotes_are_found_exactly_and_through_whitespace_quote_and_case_differences()
    {
        const string text = "3. Rent\nThe rent is $500 per week.\nThe Tenant must give at least 30 days\u2019 written\n   notice before the end of the term. Pets are \"not permitted\".";
        var exact = QuoteLocator.Locate(text, "The rent is $500 per week")!;
        Assert.Equal("The rent is $500 per week", text[exact.Start..exact.End]);

        var spread = QuoteLocator.Locate(text, "at least 30 days' written notice before the end")!;
        Assert.Equal("at least 30 days\u2019 written\n   notice before the end", text[spread.Start..spread.End]);

        Assert.NotNull(QuoteLocator.Locate(text, "pets are \u201Cnot permitted\u201D"));
        Assert.NotNull(QuoteLocator.Locate(text, "\u201CThe Tenant must give \u2026 before the end of the term\u201D"));
        Assert.Null(QuoteLocator.Locate(text, "The Tenant may keep pets"));
        Assert.Null(QuoteLocator.Locate(text, "before the end \u2026 The rent is")); // pieces out of order
        Assert.Null(QuoteLocator.Locate(text, "rent")); // too short to prove anything
        Assert.Null(QuoteLocator.Locate(text, ""));
    }

    [Fact]
    public void Notice_deadlines_count_back_from_the_event()
    {
        Assert.Equal(new DateTime(2027, 2, 28), NoticeDeadlines.Compute(new DateTime(2027, 3, 31), 1, "months"));
        Assert.Equal(new DateTime(2027, 1, 1), NoticeDeadlines.Compute(new DateTime(2027, 1, 31), 30, "days"));
        Assert.Equal(new DateTime(2027, 1, 17), NoticeDeadlines.Compute(new DateTime(2027, 1, 31), 2, "Weeks"));
        Assert.Equal(new DateTime(2026, 12, 25), NoticeDeadlines.Compute(new DateTime(2026, 12, 28), 1, "business days"));
        Assert.Null(NoticeDeadlines.Compute(new DateTime(2027, 1, 31), 2, "fortnights"));
        Assert.Equal(new DateTime(2026, 12, 31), NoticeDeadlines.TermEnd(new DateTime(2026, 1, 1), 12));
    }

    [Fact]
    public void Short_contracts_are_one_chunk()
    {
        Assert.Equal(["1. Short\nText"], ContractChunker.Chunk("1. Short\nText", 1000, 100));
    }

    [Fact]
    public void Long_contracts_split_at_sections_with_overlap()
    {
        var sections = Enumerable.Range(1, 30).Select(i => $"{i}. Clause {i}\n" + new string((char)('a' + i % 26), 1000) + "\n").ToList();
        var text = string.Concat(sections);
        var chunks = ContractChunker.Chunk(text, 5000, 500);
        Assert.True(chunks.Count >= 6, $"{chunks.Count} chunks");
        Assert.All(chunks, c => Assert.True(c.Length <= 5500, $"chunk of {c.Length}"));
        Assert.All(sections, s => Assert.Contains(chunks, c => c.Contains(s))); // no section is cut
        for (var i = 1; i < chunks.Count; i++)
            Assert.StartsWith(chunks[i - 1][^500..], chunks[i]);
        Assert.Contains("30. Clause 30", chunks[^1]);
    }

    [Fact]
    public void A_section_bigger_than_a_chunk_is_cut_without_losing_text()
    {
        var text = string.Join("\n\n", Enumerable.Range(0, 40).Select(i => $"Paragraph {i} " + new string('x', 290)));
        var chunks = ContractChunker.Chunk(text, 3000, 200);
        Assert.All(chunks, c => Assert.True(c.Length <= 3200));
        for (var i = 0; i < 40; i++) Assert.Contains(chunks, c => c.Contains($"Paragraph {i} "));
    }

    [Fact]
    public void Build_merges_parts_verifies_quotes_and_computes_deadlines()
    {
        const string text = "The term ends on 30 June 2027. Either party may end this agreement by giving one month's notice before the end of the term. The fee rises by 5% each year.";
        var part1 = new ChunkReply
        {
            Summary = "A one-year agreement.", ContractType = "service agreement",
            Parties = [new PartyReply { Name = "Acme Ltd", Role = "supplier" }],
            KeyDates = [new DateReply { Label = "End of term", Kind = "end", Date = "2027-06-30", Quote = "The term ends on 30 June 2027" }],
            NoticePeriods = [new NoticeReply { Label = "Ending the agreement", Amount = 1, Unit = "months", Before = "end", Quote = "giving one month\u2019s notice before the end of the term" }],
            KeyTerms = [new TermReply { Category = "price", Title = "Fee increase", Explanation = "Up 5% a year", Quote = "The fee rises by 5% each year" }],
        };
        var part2 = new ChunkReply
        {
            Summary = "Fees go up.",
            Parties = [new PartyReply { Name = "ACME LTD", Role = "supplier" }, new PartyReply { Name = "Sam", Role = "customer" }],
            Questions = [new QuestionReply { Question = "Can the fee rise more?", Reason = "Unclear", Quote = "The fee may double at any time" }],
            KeyTerms = [new TermReply { Category = "made-up", Title = "Fee increase", Explanation = "Up 5% a year", Quote = "The fee rises by 5% each year" }],
        };
        var a = ContractAnalyzer.Build(text, [part1, part2], "Merged summary.", new DateTime(2026, 12, 27));

        Assert.Equal("Merged summary.", a.Summary);
        Assert.Equal(2, a.Parties.Count); // "ACME LTD" is the same party
        Assert.Single(a.KeyTerms); // duplicate across parts
        Assert.True(a.KeyTerms[0].Quote!.Verified);
        var notice = Assert.Single(a.KeyDates, d => d.Kind == "notice");
        Assert.Equal("2027-05-30", notice.Date);
        Assert.True(notice.Computed);
        Assert.Contains("1 months before the end date (2027-06-30)", notice.Rule);
        Assert.True(notice.Quote!.Verified); // curly apostrophe vs straight
        Assert.False(a.Questions[0].Quote!.Verified);
        Assert.Equal(1, a.UnverifiedQuotes);
    }

    [Fact]
    public void Build_works_out_the_end_from_the_start_and_term()
    {
        var reply = new ChunkReply
        {
            TermMonths = 12,
            KeyDates = [new DateReply { Label = "Start", Kind = "start", Date = "2026-03-01" }, new DateReply { Label = "Bad", Kind = "end", Date = "soon" }],
            NoticePeriods = [new NoticeReply { Label = "Not renewing", Amount = 21, Unit = "days", Before = "renewal" }],
        };
        var a = ContractAnalyzer.Build("text", [reply], null, DateTime.Today);
        Assert.Contains(a.KeyDates, d => d.Kind == "end" && d.Date == "2027-02-28" && d.Computed);
        Assert.Contains(a.KeyDates, d => d.Kind == "notice" && d.Date == "2027-02-07");
    }
}

public class ContractsApiTests : IClassFixture<AppFactory>
{
    private readonly AppFactory _factory;
    public ContractsApiTests(AppFactory factory) => _factory = factory;

    private static readonly DateTime End = DateTime.UtcNow.Date.AddDays(70);
    private static readonly DateTime Start = End.AddDays(1).AddMonths(-12);

    private static string ContractText => $"""
        RESIDENTIAL TENANCY AGREEMENT
        1. Parties
        This agreement is between Harbour Lettings Ltd (the “Landlord”) and Sam Lee (the “Tenant”).
        2. Term
        The tenancy starts on {Start:d MMMM yyyy} and runs for 12 months.
        3. Rent
        The rent is $500 per week, payable fortnightly in advance.
        4. Ending the tenancy
        The Tenant must give at least 30 days’ written notice before the end of the term.
        """;

    private static string Reply => JsonSerializer.Serialize(new
    {
        summary = "A one-year lease of a flat at $500 a week.",
        contractType = "residential lease",
        parties = new[] { new { name = "Harbour Lettings Ltd", role = "landlord" }, new { name = "Sam Lee", role = "tenant" } },
        termMonths = 12,
        keyTerms = new[]
        {
            new { category = "price", title = "Rent", explanation = "$500 a week, paid every two weeks in advance.", quote = "The rent is $500 per week" },
            new { category = "other", title = "Pets", explanation = "Pets allowed.", quote = "The Tenant may keep pets" },
        },
        keyDates = new[] { new { label = "Tenancy starts", kind = "start", date = Start.ToString("yyyy-MM-dd"), quote = "The tenancy starts on" } },
        noticePeriods = new[] { new { label = "Ending the tenancy", amount = 30, unit = "days", before = "end", quote = "at least 30 days' written notice before the end of the term" } },
        obligations = new[] { new { party = "Tenant", items = new[] { new { text = "Pay rent in advance", quote = "payable fortnightly in advance" } } } },
        questions = new[] { new { question = "Can the rent go up?", reason = "The lease doesn't say.", quote = "" } },
    });

    private static MultipartFormDataContent Upload(bool keep)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(ContractText.Split('\n').Select(l => new Paragraph(new Run(new Text(l.TrimEnd('\r')) { Space = SpaceProcessingModeValues.Preserve })))));
        }
        return new MultipartFormDataContent
        {
            { new ByteArrayContent(ms.ToArray()), "file", "lease.docx" },
            { new StringContent(keep ? "true" : "false"), "keep" },
        };
    }

    private (long Contracts, long Dates) RowsFor(string userId) =>
        ((long)_factory.Query($"SELECT COUNT(*) AS n FROM \"Contracts\" WHERE \"UserId\" = '{userId}'")[0]["n"]!,
         (long)_factory.Query($"SELECT COUNT(*) AS n FROM \"ContractDates\" WHERE \"UserId\" = '{userId}'")[0]["n"]!);

    private List<Dictionary<string, object?>> Upcoming(int id) =>
        _factory.Query($"SELECT \"Title\", \"Detail\", \"Date\", \"Route\" FROM \"AtriumUpcoming\" WHERE \"Source\" = 'contract-explainer' AND \"ItemId\" = '{id}' ORDER BY \"Date\"");

    private static string Deadline => NoticeDeadlines.Compute(NoticeDeadlines.TermEnd(Start, 12), 30, "days")!.Value.ToString("yyyy-MM-dd");

    [Fact]
    public async Task Analyse_without_keeping_stores_nothing()
    {
        _factory.Ai.Answer = () => Reply;
        var (client, userId) = await _factory.SignedInAsync();
        var r = await JsonAsync(await client.PostAsync("/api/contracts/analyze", Upload(keep: false)));
        Assert.Equal(JsonValueKind.Null, r.GetProperty("id").ValueKind);
        Assert.False(r.GetProperty("kept").GetBoolean());
        Assert.Equal("This explains the document in plain language. It is not legal advice.", r.GetProperty("disclaimer").GetString());
        var terms = r.GetProperty("analysis").GetProperty("keyTerms");
        Assert.True(terms[0].GetProperty("quote").GetProperty("verified").GetBoolean());
        Assert.False(terms[1].GetProperty("quote").GetProperty("verified").GetBoolean());
        var start = terms[0].GetProperty("quote").GetProperty("start").GetInt32();
        Assert.StartsWith("The rent is $500 per week", r.GetProperty("text").GetString()![start..]);
        Assert.Contains(r.GetProperty("dates").EnumerateArray(), d => d.GetProperty("date").GetString() == Deadline && d.GetProperty("kind").GetString() == "notice");

        Assert.Equal((0L, 0L), RowsFor(userId));
        Assert.Equal(0, (await JsonAsync(await client.GetAsync("/api/contracts"))).GetArrayLength());
    }

    [Fact]
    public async Task Kept_contracts_feed_confirmed_dates_to_upcoming_and_delete_cleanly()
    {
        _factory.Ai.Answer = () => Reply;
        var (client, userId) = await _factory.SignedInAsync();
        var (other, _) = await _factory.SignedInAsync();

        var kept = await JsonAsync(await client.PostAsync("/api/contracts/analyze", Upload(keep: true)));
        var id = kept.GetProperty("id").GetInt32();
        Assert.True(kept.GetProperty("kept").GetBoolean());
        Assert.Equal("residential lease", kept.GetProperty("contractType").GetString());
        var notice = kept.GetProperty("dates").EnumerateArray().Single(d => d.GetProperty("kind").GetString() == "notice");
        Assert.False(notice.GetProperty("confirmed").GetBoolean());
        Assert.Equal(Deadline, notice.GetProperty("date").GetString());

        Assert.Empty(Upcoming(id)); // unconfirmed dates stay out

        var dateId = notice.GetProperty("id").GetInt32();
        await JsonAsync(await client.PutAsync($"/api/contracts/{id}/dates/{dateId}", JsonContent("""{"confirmed":true}""")));
        var item = Assert.Single(Upcoming(id));
        Assert.StartsWith("Give notice by", (string)item["Title"]!);
        Assert.Equal("lease · notice deadline", item["Detail"]);
        Assert.Equal(Deadline, item["Date"]);
        Assert.Equal($"/contracts/{id}", item["Route"]);

        var added = await JsonAsync(await client.PostAsync($"/api/contracts/{id}/dates", JsonContent($$"""{"label":"Rent review","date":"{{Day(10)}}"}""")));
        Assert.Contains(added.GetProperty("dates").EnumerateArray(), d => d.GetProperty("label").GetString() == "Rent review" && d.GetProperty("confirmed").GetBoolean());
        Assert.Equal(2, Upcoming(id).Count);
        await JsonAsync(await client.PostAsync($"/api/contracts/{id}/dates", JsonContent("""{"label":"x","date":"tomorrow"}""")), HttpStatusCode.BadRequest);

        // Someone else sees none of it.
        await JsonAsync(await other.GetAsync($"/api/contracts/{id}"), HttpStatusCode.NotFound);
        await JsonAsync(await other.GetAsync($"/api/contracts/{id}/file"), HttpStatusCode.NotFound);
        await JsonAsync(await other.PutAsync($"/api/contracts/{id}/dates/{dateId}", JsonContent("""{"confirmed":false}""")), HttpStatusCode.NotFound);
        await JsonAsync(await other.PostAsync($"/api/contracts/{id}/dates", JsonContent($$"""{"label":"x","date":"{{Day(1)}}"}""")), HttpStatusCode.NotFound);
        await JsonAsync(await other.DeleteAsync($"/api/contracts/{id}/dates/{dateId}"), HttpStatusCode.NotFound);
        await JsonAsync(await other.PostAsync($"/api/contracts/{id}/analyze", null), HttpStatusCode.NotFound);
        await JsonAsync(await other.DeleteAsync($"/api/contracts/{id}"), HttpStatusCode.NotFound);
        Assert.Equal(0, (await JsonAsync(await other.GetAsync("/api/contracts"))).GetArrayLength());

        var file = await client.GetAsync($"/api/contracts/{id}/file");
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("lease.docx", file.Content.Headers.ContentDisposition?.FileName?.Trim('"'));

        // Re-analysing keeps the dates the user confirmed or added.
        var again = await JsonAsync(await client.PostAsync($"/api/contracts/{id}/analyze", null));
        Assert.Contains(again.GetProperty("dates").EnumerateArray(), d => d.GetProperty("kind").GetString() == "notice" && d.GetProperty("confirmed").GetBoolean());
        Assert.Contains(again.GetProperty("dates").EnumerateArray(), d => d.GetProperty("label").GetString() == "Rent review");
        Assert.Single(again.GetProperty("dates").EnumerateArray(), d => d.GetProperty("kind").GetString() == "notice");

        await JsonAsync(await client.DeleteAsync($"/api/contracts/{id}"));
        await JsonAsync(await client.GetAsync($"/api/contracts/{id}"), HttpStatusCode.NotFound);
        Assert.Empty(Upcoming(id));
        Assert.Equal((0L, 0L), RowsFor(userId));
    }

    [Fact]
    public async Task Without_ai_a_kept_contract_is_saved_and_an_unkept_one_is_refused()
    {
        using var noAi = new AppFactory();
        noAi.Ai.Available = false;
        var (client, userId) = await noAi.SignedInAsync();
        (long, long) Rows(string u) =>
            ((long)noAi.Query($"SELECT COUNT(*) AS n FROM \"Contracts\" WHERE \"UserId\" = '{u}'")[0]["n"]!,
             (long)noAi.Query($"SELECT COUNT(*) AS n FROM \"ContractDates\" WHERE \"UserId\" = '{u}'")[0]["n"]!);
        Assert.False((await JsonAsync(await client.GetAsync("/api/contracts/status"))).GetProperty("ai").GetBoolean());
        var refused = await JsonAsync(await client.PostAsync("/api/contracts/analyze", Upload(keep: false)), HttpStatusCode.ServiceUnavailable);
        Assert.True(refused.GetProperty("aiUnavailable").GetBoolean());
        Assert.Equal((0L, 0L), Rows(userId));

        var kept = await JsonAsync(await client.PostAsync("/api/contracts/analyze", Upload(keep: true)));
        Assert.Contains("AI isn't set up", kept.GetProperty("analysisError").GetString());
        Assert.Equal(JsonValueKind.Null, kept.GetProperty("analysis").ValueKind);
        Assert.Contains("RESIDENTIAL TENANCY AGREEMENT\n1. Parties", kept.GetProperty("text").GetString());
        var listed = Assert.Single((await JsonAsync(await client.GetAsync("/api/contracts"))).EnumerateArray().ToList());
        Assert.Equal(0, listed.GetProperty("analysed").GetInt32());

        // A scan can't be read without AI: refused, nothing kept.
        var scan = await JsonAsync(await client.PostAsync("/api/contracts/analyze", ScanUpload(keep: true)), HttpStatusCode.BadRequest);
        Assert.Contains("scan", scan.GetProperty("message").GetString());
        Assert.Equal((1L, 0L), Rows(userId));
    }

    /// <summary>A one-page PDF with no text on it, as a scanner makes (no image needed: PDFium renders the blank page).</summary>
    internal static byte[] BlankPdf()
    {
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Contents 4 0 R /Resources << >> >>",
            "<< /Length 0 >>\nstream\n\nendstream",
        };
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static MultipartFormDataContent ScanUpload(bool keep) => new()
    {
        { new ByteArrayContent(BlankPdf()), "file", "scanned-lease.pdf" },
        { new StringContent(keep ? "true" : "false"), "keep" },
    };

    [Fact]
    public async Task A_scanned_pdf_is_read_through_vision_and_marked_as_read_from_images()
    {
        _factory.Ai.Answer = () => _factory.Ai.Prompts.LastOrDefault() == "Transcribe this page." ? ContractText : Reply;
        var (client, _) = await _factory.SignedInAsync();
        var r = await JsonAsync(await client.PostAsync("/api/contracts/analyze", ScanUpload(keep: false)));
        Assert.True(r.GetProperty("textFromImages").GetBoolean());
        Assert.Contains("The rent is $500 per week", r.GetProperty("text").GetString());
        Assert.True(r.GetProperty("analysis").GetProperty("keyTerms")[0].GetProperty("quote").GetProperty("verified").GetBoolean());
    }

    [Fact]
    public async Task A_provider_failure_is_a_plain_message_and_a_kept_contract_survives_it()
    {
        _factory.Ai.Answer = () => null;
        var (client, userId) = await _factory.SignedInAsync();
        var down = await JsonAsync(await client.PostAsync("/api/contracts/analyze", Upload(keep: false)), HttpStatusCode.BadGateway);
        Assert.Contains("didn't answer", down.GetProperty("message").GetString());
        var kept = await JsonAsync(await client.PostAsync("/api/contracts/analyze", Upload(keep: true)));
        Assert.Contains("The contract is saved", kept.GetProperty("analysisError").GetString());
        Assert.Equal((1L, 0L), RowsFor(userId));
        _factory.Ai.Answer = () => "{ not json";
        await JsonAsync(await client.PostAsync($"/api/contracts/{kept.GetProperty("id").GetInt32()}/analyze", null), HttpStatusCode.BadGateway);
    }

    [Fact]
    public async Task Every_endpoint_needs_a_session()
    {
        var anon = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/contracts")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/contracts/1/file")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsync("/api/contracts/analyze", Upload(keep: false))).StatusCode);
    }

    [Fact]
    public async Task Uploads_are_validated()
    {
        var (client, _) = await _factory.SignedInAsync();
        using var exe = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "file", "lease.exe" }, { new StringContent("false"), "keep" } };
        await JsonAsync(await client.PostAsync("/api/contracts/analyze", exe), HttpStatusCode.BadRequest);
        using var broken = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes("not a pdf")), "file", "lease.pdf" }, { new StringContent("false"), "keep" } };
        await JsonAsync(await client.PostAsync("/api/contracts/analyze", broken), HttpStatusCode.BadRequest);
        using var big = new MultipartFormDataContent { { new ByteArrayContent(new byte[11 * 1024 * 1024]), "file", "lease.pdf" }, { new StringContent("false"), "keep" } };
        Assert.True((await client.PostAsync("/api/contracts/analyze", big)).StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge);
    }

    private static StringContent JsonContent(string json) => new(json, Encoding.UTF8, "application/json");
}
