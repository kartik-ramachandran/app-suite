using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using JobHunt.Api.Features;
using static JobHunt.Api.Tests.Http;

namespace JobHunt.Api.Tests;

public class ClaimCheckerTests
{
    private const string Original = """
        Jane Doe
        Senior Software Engineer, Acme Corporation — March 2019 to June 2022
        - Managed five engineers and cut build times by 40%.
        - Moved 1,200 services to Kubernetes.
        Software Engineer at Initech, 2016 – 2019
        BSc Computer Science, University of Leeds, 2015
        """;

    [Fact]
    public void Reworded_true_claims_are_not_flagged()
    {
        var tailored = """
            Senior Software Engineer — Acme Corp (Mar 2019 – Jun 2022)
            - Led a team of 5 engineers and reduced build times by 40%.
            - Migrated 1200 services onto Kubernetes.
            Software Engineer at Initech (2016–2019)
            Computer Science degree from the University of Leeds (2015).
            """;
        Assert.Empty(ClaimChecker.Check(Original, tailored));
    }

    [Fact]
    public void Invented_employer_date_and_number_are_flagged()
    {
        var tailored = """
            Engineering Manager at Globex Industries, January 2014 – 2016
            - Managed 12 engineers and cut build times by 40%.
            """;
        var flags = ClaimChecker.Check(Original, tailored);
        Assert.Contains(flags, f => f.Kind == "name" && f.Text.Contains("Globex"));
        Assert.Contains(flags, f => f.Kind == "date" && f.Text.Contains("2014"));
        Assert.Contains(flags, f => f.Kind == "number" && f.Text == "12");
        Assert.DoesNotContain(flags, f => f.Text == "40");
        Assert.DoesNotContain(flags, f => f.Text == "2016");
    }

    [Fact]
    public void A_new_month_for_a_known_year_is_flagged()
    {
        var flags = ClaimChecker.Check(Original, "Software Engineer at Initech, May 2016 – 2019");
        var date = Assert.Single(flags);
        Assert.Equal("date", date.Kind);
        Assert.Contains("not this month", date.Message);
    }

    [Fact]
    public void Html_pages_are_reduced_to_their_text()
    {
        var (title, text) = JobAdFetcher.HtmlToText("""
            <html><head><title>Data Analyst &amp; Co</title><style>.x{}</style><script>var secret = 1;</script></head>
            <body><nav><a href="/">Home</a> Jobs Login</nav><header>Site header</header>
            <main><h1>Data Analyst</h1><p>We need <b>SQL</b> skills.</p><ul><li>Python</li><li>Excel</li></ul></main>
            <footer>Cookie policy</footer></body></html>
            """);
        Assert.Equal("Data Analyst & Co", title);
        Assert.Contains("We need SQL skills.", text);
        Assert.Contains("Python", text);
        Assert.DoesNotContain("secret", text);
        Assert.DoesNotContain("Login", text);
        Assert.DoesNotContain("Cookie", text);
    }

    [Fact]
    public void Docx_export_opens_and_contains_the_sections()
    {
        var bytes = CvExport.ToDocx(new ExportDocument("Curriculum vitae",
            [("Summary", "Engineer with ten years' experience."), ("Experience", "Acme Corp\n- Led five engineers\n- Cut build times")]));
        using var doc = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        var text = string.Join("\n", doc.MainDocumentPart!.Document!.Body!.Elements<DocumentFormat.OpenXml.Wordprocessing.Paragraph>().Select(p => p.InnerText));
        Assert.Contains("Curriculum vitae", text);
        Assert.Contains("Summary", text);
        Assert.Contains("Experience", text);
        Assert.Contains("• Led five engineers", text);
        Assert.Contains("<li>Cut build times</li>", CvExport.ToHtml(new ExportDocument("CV", [("Experience", "- Cut build times")])));
        Assert.Contains("&lt;script&gt;", CvExport.ToHtml(new ExportDocument("CV", [("X", "<script>")])));
    }
}

public class JobUpcomingTests
{
    [Fact]
    public void Today_is_the_users_date_within_a_day_of_utc()
    {
        var utc = new DateTime(2026, 12, 28, 20, 0, 0, DateTimeKind.Utc); // 9am on the 29th in New Zealand
        Assert.Equal("2026-12-29", UserDay.Today("2026-12-29", utc));
        Assert.Equal("2026-12-27", UserDay.Today("2026-12-27", utc));
        Assert.Equal("2026-12-28", UserDay.Today("2027-03-01", utc)); // too far off: UTC's
        Assert.Equal("2026-12-28", UserDay.Today("tomorrow", utc));
        Assert.Equal("2026-12-28", UserDay.Today(null, utc));
    }

    private static ApplicationRow App(string status, string? interview, string? follow) => new()
    {
        Id = 7, Company = "Initech", Role = "Analyst", Status = status, InterviewDate = interview, FollowUpDate = follow, Contacts = "Bill",
    };

    [Fact]
    public void Open_applications_give_interview_and_follow_up_items()
    {
        var items = JobUpcoming.Items(App("applied", "2027-01-05", "2027-01-03"));
        Assert.Equal(2, items.Count);
        Assert.Contains(items, i => i.Title == "Interview: Analyst at Initech" && i.Date == "2027-01-05" && i.Detail == "Bill" && i.Route == "/applications");
        Assert.Contains(items, i => i.Title == "Follow up: Analyst at Initech" && i.Date == "2027-01-03");
    }

    [Theory]
    [InlineData("rejected")]
    [InlineData("withdrawn")]
    public void Closed_applications_give_nothing(string status) => Assert.Empty(JobUpcoming.Items(App(status, "2027-01-05", "2027-01-03")));

    [Fact]
    public void An_offer_needs_no_follow_up_and_bad_dates_are_skipped()
    {
        Assert.Single(JobUpcoming.Items(App("offer", "2027-01-05", "2027-01-03")));
        Assert.Empty(JobUpcoming.Items(App("applied", "soon", null)));
    }

    [Fact]
    public void Pdf_html_is_pinned_with_a_policy_that_loads_nothing()
    {
        var html = HtmlPdf.Pin(CvExport.ToHtml(new ExportDocument("CV", [("X", "<img src=http://evil.example/x>")])));
        Assert.Contains("Content-Security-Policy", html);
        Assert.Contains("default-src 'none'", html);
        Assert.DoesNotContain("<img", html);
    }
}

public class JobHuntApiTests : IClassFixture<AppFactory>
{
    private readonly AppFactory _factory;
    public JobHuntApiTests(AppFactory factory) => _factory = factory;

    private const string CvText = "Jane Doe\nSenior Engineer at Acme Corp, 2019 – 2022\n- Managed five engineers\n- Cut build times by 40%";
    private const string AdText = "We are hiring a Lead Engineer to run a platform team. Kubernetes, mentoring and delivery.";

    [Fact]
    public async Task Every_endpoint_needs_a_session()
    {
        var anon = _factory.CreateClient();
        foreach (var path in new[] { "/api/job-hunt/cvs", "/api/job-hunt/applications", "/api/job-hunt/status", "/api/job-hunt/tailorings" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Job_ad_urls_on_private_networks_are_refused()
    {
        var (client, _) = await _factory.SignedInAsync();
        foreach (var url in new[] { "http://127.0.0.1:1/job", "http://localhost:5365/api/job-hunt/cvs", "http://169.254.169.254/latest/meta-data", "http://[::1]/x", "http://10.0.0.1/x" })
        {
            var body = await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/ads/fetch", new { url }), HttpStatusCode.BadRequest);
            Assert.Contains("private", body.GetProperty("message").GetString());
        }
        var bad = await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/ads/fetch", new { url = "file:///etc/passwd" }), HttpStatusCode.BadRequest);
        Assert.Contains("http", bad.GetProperty("message").GetString());
        // A saved ad's link must be a web address too (it is shown as a link).
        await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/ads", new { title = "x", body = AdText, url = "javascript:alert(1)" }), HttpStatusCode.BadRequest);
        var ad = await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/ads", new { title = "x", body = AdText }));
        await JsonAsync(await client.PutAsJsonAsync($"/api/job-hunt/ads/{ad.GetProperty("id").GetInt32()}", new { title = "x", body = AdText, url = "javascript:alert(1)" }), HttpStatusCode.BadRequest);
        await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/applications", new { company = "A", role = "B", adUrl = "javascript:alert(1)" }), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Cvs_ads_and_applications_are_private_to_their_owner()
    {
        var (owner, _) = await _factory.SignedInAsync();
        var (other, _) = await _factory.SignedInAsync();

        var cvId = (await JsonAsync(await owner.PostAsJsonAsync("/api/job-hunt/cvs", new { title = "Main", body = CvText }))).GetProperty("id").GetInt32();
        var adId = (await JsonAsync(await owner.PostAsJsonAsync("/api/job-hunt/ads", new { title = "Lead Engineer", company = "Globex", body = AdText }))).GetProperty("id").GetInt32();
        var appId = (await JsonAsync(await owner.PostAsJsonAsync("/api/job-hunt/applications", new { company = "Globex", role = "Lead Engineer", adId, cvId }))).GetProperty("id").GetInt32();

        foreach (var path in new[] { $"/api/job-hunt/cvs/{cvId}", $"/api/job-hunt/ads/{adId}", $"/api/job-hunt/applications/{appId}", $"/api/job-hunt/applications/{appId}/practice" })
        {
            await JsonAsync(await other.GetAsync(path), HttpStatusCode.NotFound);
            Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync(path.Replace("/practice", ""))).StatusCode);
        }
        await JsonAsync(await other.PutAsJsonAsync($"/api/job-hunt/cvs/{cvId}", new { title = "x", body = CvText }), HttpStatusCode.NotFound);
        await JsonAsync(await other.PutAsJsonAsync($"/api/job-hunt/ads/{adId}", new { title = "x", body = AdText }), HttpStatusCode.NotFound);
        await JsonAsync(await other.PutAsJsonAsync($"/api/job-hunt/applications/{appId}/status", new { status = "offer" }), HttpStatusCode.NotFound);
        await JsonAsync(await other.PutAsJsonAsync($"/api/job-hunt/applications/{appId}", new { company = "x", role = "y" }), HttpStatusCode.NotFound);
        await JsonAsync(await other.PostAsJsonAsync("/api/job-hunt/tailor", new { cvId, adId }), HttpStatusCode.NotFound);
        await JsonAsync(await other.PostAsJsonAsync($"/api/job-hunt/applications/{appId}/practice", new { }), HttpStatusCode.NotFound);
        // Linking someone else's CV to your own application is refused.
        await JsonAsync(await other.PostAsJsonAsync("/api/job-hunt/applications", new { company = "x", role = "y", cvId }), HttpStatusCode.BadRequest);
        Assert.Equal(0, (await JsonAsync(await other.GetAsync("/api/job-hunt/applications"))).GetArrayLength());

        Assert.Equal("Main", (await JsonAsync(await owner.GetAsync($"/api/job-hunt/cvs/{cvId}"))).GetProperty("title").GetString());
        Assert.Equal(1, (await JsonAsync(await owner.GetAsync("/api/job-hunt/applications"))).GetArrayLength());
    }

    private List<Dictionary<string, object?>> Upcoming(int id) =>
        _factory.Query($"SELECT \"Title\", \"Detail\", \"Date\", \"Route\", \"Source\" FROM \"AtriumUpcoming\" WHERE \"Source\" = 'job-hunt' AND \"ItemId\" = '{id}' ORDER BY \"Date\"");

    [Fact]
    public async Task Applications_move_through_the_pipeline_and_write_atrium_upcoming()
    {
        var (client, _) = await _factory.SignedInAsync();
        var created = await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/applications",
            new { company = "Initech", role = "Analyst", status = "saved", followUpDate = Day(3), interviewDate = Day(5), contacts = "Bill (recruiter)" }));
        var id = created.GetProperty("id").GetInt32();
        Assert.Equal(JsonValueKind.Null, created.GetProperty("appliedDate").ValueKind);

        var rows = Upcoming(id);
        Assert.Equal(2, rows.Count);
        Assert.Equal("Follow up: Analyst at Initech", rows[0]["Title"]);
        Assert.Equal(Day(3), rows[0]["Date"]);
        Assert.Equal("Interview: Analyst at Initech", rows[1]["Title"]);
        Assert.Equal("Bill (recruiter)", rows[1]["Detail"]);
        Assert.Equal("/applications", rows[1]["Route"]);

        var applied = await JsonAsync(await client.PutAsJsonAsync($"/api/job-hunt/applications/{id}/status", new { status = "applied", today = Day(1) }));
        Assert.Equal(Day(1), applied.GetProperty("appliedDate").GetString()); // the user's date, a day ahead of UTC
        Assert.Equal("status: applied", Upcoming(id)[0]["Detail"]);
        await JsonAsync(await client.PutAsJsonAsync($"/api/job-hunt/applications/{id}/status", new { status = "hired" }), HttpStatusCode.BadRequest);
        await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/applications", new { company = "A", role = "B", followUpDate = "next week" }), HttpStatusCode.BadRequest);

        // Moving the interview rewrites the rows; closing the application removes them.
        await JsonAsync(await client.PutAsJsonAsync($"/api/job-hunt/applications/{id}",
            new { company = "Initech", role = "Analyst", status = "interviewing", interviewDate = Day(9) }));
        var moved = Assert.Single(Upcoming(id));
        Assert.Equal(Day(9), moved["Date"]);
        await JsonAsync(await client.PutAsJsonAsync($"/api/job-hunt/applications/{id}",
            new { company = "Initech", role = "Analyst", status = "rejected", interviewDate = Day(9), notes = "Not this time" }));
        Assert.Empty(Upcoming(id));

        var again = (await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/applications", new { company = "Hooli", role = "PM", interviewDate = Day(2) }))).GetProperty("id").GetInt32();
        Assert.Single(Upcoming(again));
        await JsonAsync(await client.DeleteAsync($"/api/job-hunt/applications/{again}"));
        Assert.Empty(Upcoming(again));
        await JsonAsync(await client.GetAsync($"/api/job-hunt/applications/{again}"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tailoring_flags_invented_claims_and_exports()
    {
        var reply = JsonSerializer.Serialize(new
        {
            sections = new[] { new { heading = "Experience", body = "Senior Engineer at Acme Corp, 2019 – 2022\n- Led 5 engineers\n- Director at Globex Labs since 2015, grew revenue 300%" } },
            changes = new[] { new { what = "Led with team leadership", why = "The ad asks for mentoring" } },
            unsupportedClaims = new[] { "Director at Globex Labs" },
            coverLetter = "Dear team,\n\nI led five engineers at Acme Corp.",
        });
        _factory.Ai.Answer = () => reply;
        var (client, _) = await _factory.SignedInAsync();
        var cvId = (await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/cvs", new { title = "Main", body = CvText }))).GetProperty("id").GetInt32();
        var adId = (await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/ads", new { title = "Lead Engineer", body = AdText }))).GetProperty("id").GetInt32();

        var t = await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/tailor", new { cvId, adId }));
        var flags = t.GetProperty("flags").EnumerateArray().ToList();
        Assert.Contains(flags, f => f.GetProperty("kind").GetString() == "name" && f.GetProperty("text").GetString()!.Contains("Globex"));
        Assert.Contains(flags, f => f.GetProperty("kind").GetString() == "date" && f.GetProperty("text").GetString() == "2015");
        Assert.Contains(flags, f => f.GetProperty("kind").GetString() == "number" && f.GetProperty("text").GetString() == "300");
        Assert.DoesNotContain(flags, f => f.GetProperty("where").GetString() == "letter");
        Assert.Equal(CvText, t.GetProperty("originalText").GetString());
        var id = t.GetProperty("id").GetInt32();

        var docx = await client.GetAsync($"/api/job-hunt/tailorings/{id}/export?part=cv&format=docx");
        Assert.Equal(HttpStatusCode.OK, docx.StatusCode);
        using (var doc = WordprocessingDocument.Open(new MemoryStream(await docx.Content.ReadAsByteArrayAsync()), false))
            Assert.Contains("Experience", doc.MainDocumentPart!.Document!.Body!.InnerText);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/job-hunt/tailorings/{id}/export?part=letter&format=docx")).StatusCode);
        await JsonAsync(await client.GetAsync($"/api/job-hunt/tailorings/{id}/export?part=cv&format=rtf"), HttpStatusCode.BadRequest);

        // PDF through the browser on this computer, or a clear 503 when there is none.
        var pdf = await client.GetAsync($"/api/job-hunt/tailorings/{id}/export?part=letter&format=pdf");
        if (new HtmlPdf(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()).BrowserPath() is null)
            Assert.Equal(HttpStatusCode.ServiceUnavailable, pdf.StatusCode);
        else
        {
            Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));
        }

        var (other, _) = await _factory.SignedInAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/job-hunt/tailorings/{id}/export?part=cv&format=docx")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/job-hunt/tailorings/{id}")).StatusCode);

        _factory.Ai.Answer = () => "not json at all";
        await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/tailor", new { cvId, adId }), HttpStatusCode.BadGateway);
        _factory.Ai.Answer = () => null;
        var down = await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/tailor", new { cvId, adId }), HttpStatusCode.BadGateway);
        Assert.Contains("didn't answer", down.GetProperty("message").GetString());
        await JsonAsync(await client.DeleteAsync($"/api/job-hunt/tailorings/{id}"));
        await JsonAsync(await client.GetAsync($"/api/job-hunt/tailorings/{id}/export"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Interview_practice_keeps_questions_and_feedback()
    {
        _factory.Ai.Answer = () => """{"questions":[{"category":"behavioural","question":"Tell me about a time you led a team.","why":"leadership"},{"category":"weird","question":"Why us?","why":"motivation"}]}""";
        var (client, _) = await _factory.SignedInAsync();
        var appId = (await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/applications", new { company = "Globex", role = "Lead" }))).GetProperty("id").GetInt32();

        var session = await JsonAsync(await client.PostAsJsonAsync($"/api/job-hunt/applications/{appId}/practice", new { }));
        var questions = session.GetProperty("questions");
        Assert.Equal(2, questions.GetArrayLength());
        Assert.Equal("behavioural", questions[1].GetProperty("category").GetString());
        var sessionId = session.GetProperty("id").GetInt32();

        _factory.Ai.Answer = () => """{"situation":{"present":true,"note":"clear"},"task":{"present":true,"note":""},"action":{"present":true,"note":"good"},"result":{"present":false,"note":"no outcome"},"specifics":"vague","length":"about right","relevance":"relevant","overall":"Add the result.","strongerAnswer":"At Acme I led five engineers… [your result here]"}""";
        var answered = await JsonAsync(await client.PostAsJsonAsync($"/api/job-hunt/practice/{sessionId}/answer", new { index = 0, answer = "At Acme I led five engineers through a migration." }));
        var attempt = answered.GetProperty("questions")[0].GetProperty("attempts")[0];
        Assert.False(attempt.GetProperty("feedback").GetProperty("result").GetProperty("present").GetBoolean());
        Assert.Equal(9, attempt.GetProperty("words").GetInt32());
        await JsonAsync(await client.PostAsJsonAsync($"/api/job-hunt/practice/{sessionId}/answer", new { index = 7, answer = "Long enough answer here" }), HttpStatusCode.BadRequest);
        Assert.Single((await JsonAsync(await client.GetAsync($"/api/job-hunt/applications/{appId}/practice"))).EnumerateArray());

        var (other, _) = await _factory.SignedInAsync();
        await JsonAsync(await other.PostAsJsonAsync($"/api/job-hunt/practice/{sessionId}/answer", new { index = 0, answer = "Long enough answer here" }), HttpStatusCode.NotFound);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/job-hunt/practice/{sessionId}")).StatusCode);
        await JsonAsync(await client.DeleteAsync($"/api/job-hunt/practice/{sessionId}"));
    }

    [Fact]
    public async Task Cv_upload_reads_a_docx_and_refuses_other_files()
    {
        var (client, _) = await _factory.SignedInAsync();
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new DocumentFormat.OpenXml.Wordprocessing.Document(new DocumentFormat.OpenXml.Wordprocessing.Body(
                new DocumentFormat.OpenXml.Wordprocessing.Paragraph(new DocumentFormat.OpenXml.Wordprocessing.Run(new DocumentFormat.OpenXml.Wordprocessing.Text("Jane Doe"))),
                new DocumentFormat.OpenXml.Wordprocessing.Paragraph(new DocumentFormat.OpenXml.Wordprocessing.Run(new DocumentFormat.OpenXml.Wordprocessing.Text("Engineer at Acme Corp, 2019 to 2022")))));
        }
        using var form = new MultipartFormDataContent { { new ByteArrayContent(ms.ToArray()), "file", "jane-cv.docx" } };
        var cv = await JsonAsync(await client.PostAsync("/api/job-hunt/cvs/upload", form));
        Assert.Equal("Jane Doe\nEngineer at Acme Corp, 2019 to 2022", cv.GetProperty("body").GetString());
        Assert.Equal("jane-cv", cv.GetProperty("title").GetString());

        using var bad = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "file", "cv.exe" } };
        await JsonAsync(await client.PostAsync("/api/job-hunt/cvs/upload", bad), HttpStatusCode.BadRequest);
        using var big = new MultipartFormDataContent { { new ByteArrayContent(new byte[11 * 1024 * 1024]), "file", "cv.pdf" } };
        Assert.True((await client.PostAsync("/api/job-hunt/cvs/upload", big)).StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge);
    }
}

/// <summary>A server with no AI and no speech-to-text: the AI steps say so, everything else works.</summary>
public class JobHuntWithoutAiTests : IClassFixture<AppFactory>
{
    private readonly AppFactory _factory;
    public JobHuntWithoutAiTests(AppFactory factory) { _factory = factory; _factory.Ai.Available = false; }

    [Fact]
    public async Task Ai_and_voice_steps_explain_themselves()
    {
        var (client, _) = await _factory.SignedInAsync();
        var status = await JsonAsync(await client.GetAsync("/api/job-hunt/status"));
        Assert.False(status.GetProperty("ai").GetBoolean());
        Assert.False(status.GetProperty("voice").GetBoolean());

        var cvId = (await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/cvs", new { title = "Main", body = "Jane Doe\nEngineer at Acme, 2019 – 2022" }))).GetProperty("id").GetInt32();
        var adId = (await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/ads", new { title = "Lead", body = "We are hiring a lead engineer for our platform team." }))).GetProperty("id").GetInt32();
        var r = await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/tailor", new { cvId, adId }), HttpStatusCode.ServiceUnavailable);
        Assert.Contains("AI isn't set up", r.GetProperty("message").GetString());
        Assert.True(r.GetProperty("aiUnavailable").GetBoolean());

        using var audio = new MultipartFormDataContent { { new ByteArrayContent(new byte[4000]), "audio", "answer.webm" } };
        var v = await JsonAsync(await client.PostAsync("/api/job-hunt/transcribe", audio), HttpStatusCode.ServiceUnavailable);
        Assert.Contains("Type your answer", v.GetProperty("message").GetString());

        var appId = (await JsonAsync(await client.PostAsJsonAsync("/api/job-hunt/applications", new { company = "Globex", role = "Lead", cvId, adId }))).GetProperty("id").GetInt32();
        await JsonAsync(await client.PostAsJsonAsync($"/api/job-hunt/applications/{appId}/practice", new { }), HttpStatusCode.ServiceUnavailable);
        await JsonAsync(await client.GetAsync($"/api/job-hunt/applications/{appId}/practice"));
    }
}
