using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using JobHunt.Api.Data;
using JobHunt.Api.Services;
using JobHunt.Api.Services.Security;

namespace JobHunt.Api.Features;

/// <summary>
/// Job hunt: CV versions, job ads, AI tailoring with our own claim check,
/// DOCX/PDF export, the applications pipeline and interview practice (typed or
/// spoken). Everything but tailoring and practice feedback works without AI.
/// </summary>
[ApiController]
[Authorize]
[Route("api/job-hunt")]
public sealed partial class JobHuntController : ControllerBase
{
    private const int MaxCvChars = 40_000;
    private const int MaxAdChars = 20_000;
    private const long MaxUploadBytes = 10 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AppDbContext _db;
    private readonly AiClient _ai;
    private readonly DocumentText _docs;
    private readonly JobAdFetcher _fetcher;
    private readonly JobUpcoming _upcoming;
    private readonly ILogger<JobHuntController> _logger;

    public JobHuntController(AppDbContext db, AiClient ai, DocumentText docs, JobAdFetcher fetcher, JobUpcoming upcoming, ILogger<JobHuntController> logger)
    {
        _db = db;
        _ai = ai;
        _docs = docs;
        _fetcher = fetcher;
        _upcoming = upcoming;
        _logger = logger;
    }

    /// <summary>What works on this computer: AI steps, spoken answers, PDF export.</summary>
    [HttpGet("status")]
    public IActionResult Status([FromServices] Transcriber voice, [FromServices] HtmlPdf pdf) =>
        Ok(new { ai = _ai.IsAvailable, voice = voice.IsAvailable, pdf = pdf.BrowserPath() != null, aiMessage = AiClient.NotSetUp, voiceMessage = Transcriber.NotSetUp });

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private static string Now() => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
    private static string Cap(string? s, int max) { var t = (s ?? "").Trim(); return t.Length > max ? t[..max] : t; }
    private static string? Opt(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : Cap(s, max);

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex IsoDate();

    /// <summary>A valid yyyy-MM-dd, null for blank; throws for anything else.</summary>
    private static string? DateOrNull(string? s, string field)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        if (!IsoDate().IsMatch(t) || !DateTime.TryParseExact(t, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out _))
            throw new ArgumentException($"{field} must be a date (yyyy-MM-dd).");
        return t;
    }

    private IActionResult Bad(string message) => BadRequest(new { message });
    private IActionResult Missing(string what) => NotFound(new { message = $"{what} not found." });

    // ═══════════════════════════ CVs ═══════════════════════════

    [HttpGet("cvs")]
    public async Task<IActionResult> ListCvs() =>
        Ok(await _db.Database.SqlQuery<CvRow>($@"SELECT ""Id"", ""Title"", ""Body"", ""SourceName"", ""CreatedAt"", ""UpdatedAt"" FROM ""JobCvs"" WHERE ""UserId""={UserId} ORDER BY ""UpdatedAt"" DESC, ""Id"" DESC").ToListAsync());

    [HttpGet("cvs/{id:int}")]
    public async Task<IActionResult> GetCv(int id) => await FindCv(id) is { } cv ? Ok(cv) : Missing("CV");

    private async Task<CvRow?> FindCv(int id) =>
        (await _db.Database.SqlQuery<CvRow>($@"SELECT ""Id"", ""Title"", ""Body"", ""SourceName"", ""CreatedAt"", ""UpdatedAt"" FROM ""JobCvs"" WHERE ""Id""={id} AND ""UserId""={UserId}").ToListAsync()).FirstOrDefault();

    [HttpPost("cvs")]
    public async Task<IActionResult> CreateCv([FromBody] CvInput input)
    {
        var body = Cap(input.Body, MaxCvChars);
        if (body.Length < 20) return Bad("Paste your CV's text (at least a few lines).");
        return Ok(await InsertCv(Opt(input.Title, 120) ?? "My CV", body, null));
    }

    private async Task<CvRow> InsertCv(string title, string body, string? source)
    {
        var now = Now();
        return (await _db.Database.SqlQuery<CvRow>($@"INSERT INTO ""JobCvs"" (""UserId"", ""Title"", ""Body"", ""SourceName"", ""CreatedAt"", ""UpdatedAt"")
            VALUES ({UserId}, {title}, {body}, {source}, {now}, {now})
            RETURNING ""Id"", ""Title"", ""Body"", ""SourceName"", ""CreatedAt"", ""UpdatedAt""").ToListAsync()).First();
    }

    /// <summary>A PDF, DOCX or plain-text CV, read into a new version.</summary>
    [HttpPost("cvs/upload")]
    [RequestSizeLimit(MaxUploadBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes + 64 * 1024)]
    public async Task<IActionResult> UploadCv(IFormFile? file, [FromForm] string? title)
    {
        if (file is null || file.Length == 0) return Bad("Choose a PDF or Word (.docx) file.");
        if (file.Length > MaxUploadBytes) return Bad("That file is over 10 MB.");
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".pdf" or ".docx" or ".txt" or ".md")) return Bad("Upload a PDF, a Word .docx or a text file.");

        await using var ms = new MemoryStream();
        await file.CopyToAsync(ms, HttpContext.RequestAborted);
        var bytes = ms.ToArray();
        var text = ext switch
        {
            ".pdf" => _docs.Pdf(bytes, file.FileName),
            ".docx" => _docs.Docx(bytes, file.FileName),
            _ => Encoding.UTF8.GetString(bytes),
        };
        text = Cap(text, MaxCvChars);
        if (text.Length < 20)
            return Bad(ext == ".pdf" ? "No text could be read from that PDF (it may be a scan). Paste the text instead." : "No text could be read from that file.");
        var name = Cap(Path.GetFileName(file.FileName), 200);
        return Ok(await InsertCv(Opt(title, 120) ?? Cap(Path.GetFileNameWithoutExtension(file.FileName), 120), text, name));
    }

    [HttpPut("cvs/{id:int}")]
    public async Task<IActionResult> UpdateCv(int id, [FromBody] CvInput input)
    {
        var body = Cap(input.Body, MaxCvChars);
        if (body.Length < 20) return Bad("A CV needs at least a few lines of text.");
        var title = Opt(input.Title, 120) ?? "My CV";
        var now = Now();
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""JobCvs"" SET ""Title""={title}, ""Body""={body}, ""UpdatedAt""={now} WHERE ""Id""={id} AND ""UserId""={UserId}");
        return n == 0 ? Missing("CV") : Ok(await FindCv(id));
    }

    [HttpDelete("cvs/{id:int}")]
    public async Task<IActionResult> DeleteCv(int id)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""JobCvs"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        return n == 0 ? Missing("CV") : Ok(new { message = "Deleted." });
    }

    // ═══════════════════════════ Job ads ═══════════════════════════

    [HttpGet("ads")]
    public async Task<IActionResult> ListAds() =>
        Ok(await _db.Database.SqlQuery<AdRow>($@"SELECT ""Id"", ""Title"", ""Company"", ""Url"", ""Body"", ""CreatedAt"" FROM ""JobAds"" WHERE ""UserId""={UserId} ORDER BY ""Id"" DESC").ToListAsync());

    private async Task<AdRow?> FindAd(int id) =>
        (await _db.Database.SqlQuery<AdRow>($@"SELECT ""Id"", ""Title"", ""Company"", ""Url"", ""Body"", ""CreatedAt"" FROM ""JobAds"" WHERE ""Id""={id} AND ""UserId""={UserId}").ToListAsync()).FirstOrDefault();

    [HttpGet("ads/{id:int}")]
    public async Task<IActionResult> GetAd(int id) => await FindAd(id) is { } ad ? Ok(ad) : Missing("Job ad");

    /// <summary>Read an ad from a link (guarded fetch), for review before saving.</summary>
    [HttpPost("ads/fetch")]
    public async Task<IActionResult> FetchAd([FromBody] UrlInput input)
    {
        try
        {
            var (title, text) = await _fetcher.FetchAsync(input.Url ?? "", HttpContext.RequestAborted);
            return Ok(new { title, text, url = input.Url!.Trim() });
        }
        catch (UserFacingException ex) { return Bad(ex.Message); }
    }

    [HttpPost("ads")]
    public async Task<IActionResult> CreateAd([FromBody] AdInput input)
    {
        var body = Cap(input.Body, MaxAdChars);
        var url = Opt(input.Url, 2000);
        var title = Opt(input.Title, 160);
        if (body.Length == 0 && url != null)
        {
            try { (var t, body) = await _fetcher.FetchAsync(url, HttpContext.RequestAborted); title ??= Opt(t, 160); }
            catch (UserFacingException ex) { return Bad(ex.Message); }
        }
        if (body.Length < 20) return Bad("Paste the job ad's text, or give its link.");
        if (url != null && !OutboundHttp.TryValidateUrl(url, out _, out var err)) return Bad(err);
        var company = Opt(input.Company, 120);
        var now = Now();
        var row = (await _db.Database.SqlQuery<AdRow>($@"INSERT INTO ""JobAds"" (""UserId"", ""Title"", ""Company"", ""Url"", ""Body"", ""CreatedAt"")
            VALUES ({UserId}, {title ?? "Job ad"}, {company}, {url}, {body}, {now})
            RETURNING ""Id"", ""Title"", ""Company"", ""Url"", ""Body"", ""CreatedAt""").ToListAsync()).First();
        return Ok(row);
    }

    [HttpPut("ads/{id:int}")]
    public async Task<IActionResult> UpdateAd(int id, [FromBody] AdInput input)
    {
        var body = Cap(input.Body, MaxAdChars);
        if (body.Length < 20) return Bad("A job ad needs some text.");
        var title = Opt(input.Title, 160) ?? "Job ad";
        var company = Opt(input.Company, 120);
        var url = Opt(input.Url, 2000);
        if (url != null && !OutboundHttp.TryValidateUrl(url, out _, out var urlError)) return Bad(urlError);
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""JobAds"" SET ""Title""={title}, ""Company""={company}, ""Url""={url}, ""Body""={body} WHERE ""Id""={id} AND ""UserId""={UserId}");
        return n == 0 ? Missing("Job ad") : Ok(await FindAd(id));
    }

    [HttpDelete("ads/{id:int}")]
    public async Task<IActionResult> DeleteAd(int id)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""JobAds"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        return n == 0 ? Missing("Job ad") : Ok(new { message = "Deleted." });
    }

    // ═══════════════════════════ Tailoring ═══════════════════════════

    internal const string TailorSystem = """
        You tailor a CV to a job ad, and write a cover letter, for the person who owns the CV.

        HARD RULES — the output is sent to employers, so it must be true:
        - Use ONLY facts in the ORIGINAL CV. Never invent experience, employers, job titles, dates, qualifications, skills, tools, metrics or any number.
        - You may reorder, emphasise, shorten and reword. You may use the ad's vocabulary only for things the CV already shows.
        - Keep every employer name, date and number exactly as the CV gives it.
        - If the ad asks for something the CV doesn't show, do NOT claim it. Mention it in "changes" as a gap the person could address honestly.
        - List in "unsupportedClaims" anything in your output that is not directly supported by the CV (ideally nothing).

        Return ONLY JSON, no fences:
        {"sections":[{"heading":"Summary","body":"plain text; bullet lines start with '- '"}],
         "changes":[{"what":"what you changed","why":"why, tied to the ad"}],
         "unsupportedClaims":["..."],
         "coverLetter":"plain text, paragraphs separated by blank lines, no placeholders for facts you don't have"}
        """;

    [HttpPost("tailor")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Tailor([FromBody] TailorInput input, CancellationToken ct)
    {
        var cv = await FindCv(input.CvId);
        if (cv is null) return Missing("CV");
        var ad = await FindAd(input.AdId);
        if (ad is null) return Missing("Job ad");

        if (!_ai.IsAvailable) return AiUnavailable();
        string raw;
        try
        {
            raw = await _ai.CompleteAsync(TailorSystem,
                $"ORIGINAL CV:\n<<<\n{cv.Body}\n>>>\n\nJOB AD ({ad.Title}{(ad.Company is null ? "" : " at " + ad.Company)}):\n<<<\n{ad.Body}\n>>>", 4000, ct);
        }
        catch (UserFacingException ex) { return StatusCode(502, new { message = ex.Message }); }
        if (!LlmJson.TryParse<TailorReply>(raw, out var reply) || reply.Sections.Count == 0)
            return StatusCode(502, new { message = "The AI's answer couldn't be read. Try again." });

        var result = new TailoringResult
        {
            Sections = reply.Sections.Where(s => !string.IsNullOrWhiteSpace(s.Body)).Take(20)
                .Select(s => new CvSection { Heading = Cap(s.Heading, 120), Body = Cap(s.Body, 8000) }).ToList(),
            Changes = reply.Changes.Take(30).Select(c => new CvChange { What = Cap(c.What, 500), Why = Cap(c.Why, 500) }).ToList(),
            UnsupportedClaims = reply.UnsupportedClaims.Where(c => !string.IsNullOrWhiteSpace(c)).Take(30).Select(c => Cap(c, 500)).ToList(),
            CoverLetter = Cap(reply.CoverLetter, 8000),
        };
        result.Flags = CheckClaims(cv.Body, result);

        var title = Cap($"{ad.Title}{(ad.Company is null ? "" : " — " + ad.Company)}", 200);
        var json = JsonSerializer.Serialize(result, Json);
        var now = Now();
        var row = (await _db.Database.SqlQuery<TailoringRow>($@"INSERT INTO ""JobTailorings"" (""UserId"", ""CvId"", ""AdId"", ""Title"", ""OriginalText"", ""ResultJson"", ""CreatedAt"")
            VALUES ({UserId}, {cv.Id}, {ad.Id}, {title}, {cv.Body}, {json}, {now})
            RETURNING ""Id"", ""CvId"", ""AdId"", ""Title"", ""OriginalText"", ""ResultJson"", ""CreatedAt""").ToListAsync(ct)).First();
        return Ok(View(row));
    }

    internal static List<LocatedFlag> CheckClaims(string original, TailoringResult result)
    {
        var cvText = string.Join("\n", result.Sections.Select(s => s.Body));
        return ClaimChecker.Check(original, cvText).Select(f => new LocatedFlag { Where = "cv", Kind = f.Kind, Text = f.Text, Message = f.Message })
            .Concat(ClaimChecker.Check(original, result.CoverLetter).Select(f => new LocatedFlag { Where = "letter", Kind = f.Kind, Text = f.Text, Message = f.Message }))
            .ToList();
    }

    private static object View(TailoringRow row)
    {
        var r = JsonSerializer.Deserialize<TailoringResult>(row.ResultJson, Json) ?? new TailoringResult();
        return new
        {
            row.Id, row.CvId, row.AdId, row.Title, row.CreatedAt, row.OriginalText,
            r.Sections, r.Changes, r.UnsupportedClaims, r.CoverLetter, r.Flags,
            tailoredText = string.Join("\n\n", r.Sections.Select(s => (string.IsNullOrWhiteSpace(s.Heading) ? "" : s.Heading + "\n") + s.Body)),
        };
    }

    [HttpGet("tailorings")]
    public async Task<IActionResult> ListTailorings()
    {
        var rows = await _db.Database.SqlQuery<TailoringRow>($@"SELECT ""Id"", ""CvId"", ""AdId"", ""Title"", '' AS ""OriginalText"", ""ResultJson"", ""CreatedAt"" FROM ""JobTailorings"" WHERE ""UserId""={UserId} ORDER BY ""Id"" DESC").ToListAsync();
        return Ok(rows.Select(r =>
        {
            var res = JsonSerializer.Deserialize<TailoringResult>(r.ResultJson, Json) ?? new TailoringResult();
            return new { r.Id, r.CvId, r.AdId, r.Title, r.CreatedAt, flagCount = res.Flags.Count + res.UnsupportedClaims.Count };
        }));
    }

    private async Task<TailoringRow?> FindTailoring(int id) =>
        (await _db.Database.SqlQuery<TailoringRow>($@"SELECT ""Id"", ""CvId"", ""AdId"", ""Title"", ""OriginalText"", ""ResultJson"", ""CreatedAt"" FROM ""JobTailorings"" WHERE ""Id""={id} AND ""UserId""={UserId}").ToListAsync()).FirstOrDefault();

    [HttpGet("tailorings/{id:int}")]
    public async Task<IActionResult> GetTailoring(int id) => await FindTailoring(id) is { } row ? Ok(View(row)) : Missing("Tailored CV");

    [HttpDelete("tailorings/{id:int}")]
    public async Task<IActionResult> DeleteTailoring(int id)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""JobTailorings"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        return n == 0 ? Missing("Tailored CV") : Ok(new { message = "Deleted." });
    }

    /// <summary>The tailored CV or the cover letter as DOCX or PDF.</summary>
    [HttpGet("tailorings/{id:int}/export")]
    public async Task<IActionResult> Export(int id, [FromServices] HtmlPdf pdf, [FromQuery] string part = "cv", [FromQuery] string format = "docx")
    {
        var row = await FindTailoring(id);
        if (row is null) return Missing("Tailored CV");
        if (part is not ("cv" or "letter")) return Bad("part must be cv or letter.");
        if (format is not ("docx" or "pdf")) return Bad("format must be docx or pdf.");
        var r = JsonSerializer.Deserialize<TailoringResult>(row.ResultJson, Json) ?? new TailoringResult();
        var doc = part == "cv"
            ? new ExportDocument("Curriculum vitae", r.Sections.Select(s => (s.Heading, s.Body)).ToList())
            : new ExportDocument("Cover letter", [("", r.CoverLetter)]);
        var baseName = $"{(part == "cv" ? "cv" : "cover-letter")}-{id}";
        if (format == "docx")
            return File(CvExport.ToDocx(doc), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", baseName + ".docx");
        try
        {
            var bytes = await pdf.RenderAsync(CvExport.ToHtml(doc), HttpContext.RequestAborted);
            return File(bytes, "application/pdf", baseName + ".pdf");
        }
        catch (UserFacingException ex)
        {
            _logger.LogWarning(ex, "PDF export failed");
            return StatusCode(503, new { message = ex.Message });
        }
    }

    // ═══════════════════════════ Applications ═══════════════════════════

    private const string AppColumns = @"""Id"", ""Company"", ""Role"", ""AdUrl"", ""AdId"", ""Status"", ""AppliedDate"", ""FollowUpDate"", ""InterviewDate"", ""Contacts"", ""Notes"", ""CvId"", ""TailoringId"", ""CreatedAt"", ""UpdatedAt""";

    [HttpGet("applications")]
    public async Task<IActionResult> ListApplications() =>
        Ok(await _db.Database.SqlQueryRaw<ApplicationRow>($@"SELECT {AppColumns} FROM ""JobApplications"" WHERE ""UserId""={{0}} ORDER BY ""UpdatedAt"" DESC, ""Id"" DESC", UserId).ToListAsync());

    private async Task<ApplicationRow?> FindApplication(int id) =>
        (await _db.Database.SqlQueryRaw<ApplicationRow>($@"SELECT {AppColumns} FROM ""JobApplications"" WHERE ""Id""={{0}} AND ""UserId""={{1}}", id, UserId).ToListAsync()).FirstOrDefault();

    [HttpGet("applications/{id:int}")]
    public async Task<IActionResult> GetApplication(int id) => await FindApplication(id) is { } a ? Ok(a) : Missing("Application");

    /// <summary>Validated values, or an error message. Linked CV, ad and tailoring must be the user's own.</summary>
    private async Task<(ApplicationRow? Row, string? Error)> Validate(ApplicationInput input)
    {
        var company = Cap(input.Company, 120);
        var role = Cap(input.Role, 160);
        if (company.Length == 0 || role.Length == 0) return (null, "Give the company and the role.");
        var status = (input.Status ?? "saved").Trim().ToLowerInvariant();
        if (!JobStatuses.All.Contains(status)) return (null, "Unknown status.");
        var url = Opt(input.AdUrl, 2000);
        if (url != null && !OutboundHttp.TryValidateUrl(url, out _, out var err)) return (null, err);
        if (input.CvId is int cv && await FindCv(cv) is null) return (null, "That CV wasn't found.");
        if (input.AdId is int ad && await FindAd(ad) is null) return (null, "That job ad wasn't found.");
        if (input.TailoringId is int t && await FindTailoring(t) is null) return (null, "That tailored CV wasn't found.");
        try
        {
            return (new ApplicationRow
            {
                Company = company, Role = role, AdUrl = url, AdId = input.AdId, Status = status,
                AppliedDate = DateOrNull(input.AppliedDate, "Applied date"),
                FollowUpDate = DateOrNull(input.FollowUpDate, "Follow-up date"),
                InterviewDate = DateOrNull(input.InterviewDate, "Interview date"),
                Contacts = Opt(input.Contacts, 2000), Notes = Opt(input.Notes, 8000),
                CvId = input.CvId, TailoringId = input.TailoringId,
            }, null);
        }
        catch (ArgumentException ex) { return (null, ex.Message); }
    }

    [HttpPost("applications")]
    public async Task<IActionResult> CreateApplication([FromBody] ApplicationInput input)
    {
        var (a, error) = await Validate(input);
        if (a is null) return Bad(error!);
        if (a.Status == "applied" && a.AppliedDate is null) a.AppliedDate = UserDay.Today(input.Today);
        var now = Now();
        var row = (await _db.Database.SqlQuery<ApplicationRow>($@"INSERT INTO ""JobApplications"" (""UserId"", ""Company"", ""Role"", ""AdUrl"", ""AdId"", ""Status"", ""AppliedDate"", ""FollowUpDate"", ""InterviewDate"", ""Contacts"", ""Notes"", ""CvId"", ""TailoringId"", ""CreatedAt"", ""UpdatedAt"")
            VALUES ({UserId}, {a.Company}, {a.Role}, {a.AdUrl}, {a.AdId}, {a.Status}, {a.AppliedDate}, {a.FollowUpDate}, {a.InterviewDate}, {a.Contacts}, {a.Notes}, {a.CvId}, {a.TailoringId}, {now}, {now})
            RETURNING ""Id"", ""Company"", ""Role"", ""AdUrl"", ""AdId"", ""Status"", ""AppliedDate"", ""FollowUpDate"", ""InterviewDate"", ""Contacts"", ""Notes"", ""CvId"", ""TailoringId"", ""CreatedAt"", ""UpdatedAt""").ToListAsync()).First();
        await _upcoming.WriteAsync(row);
        return Ok(row);
    }

    [HttpPut("applications/{id:int}")]
    public async Task<IActionResult> UpdateApplication(int id, [FromBody] ApplicationInput input)
    {
        if (await FindApplication(id) is null) return Missing("Application");
        var (a, error) = await Validate(input);
        if (a is null) return Bad(error!);
        var now = Now();
        await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""JobApplications"" SET ""Company""={a.Company}, ""Role""={a.Role}, ""AdUrl""={a.AdUrl}, ""AdId""={a.AdId},
            ""Status""={a.Status}, ""AppliedDate""={a.AppliedDate}, ""FollowUpDate""={a.FollowUpDate}, ""InterviewDate""={a.InterviewDate},
            ""Contacts""={a.Contacts}, ""Notes""={a.Notes}, ""CvId""={a.CvId}, ""TailoringId""={a.TailoringId}, ""UpdatedAt""={now}
            WHERE ""Id""={id} AND ""UserId""={UserId}");
        var updated = (await FindApplication(id))!;
        await _upcoming.WriteAsync(updated);
        return Ok(updated);
    }

    /// <summary>Move along the pipeline (the board's drag and the list's select). Moving to "applied" stamps today if no date is set.</summary>
    [HttpPut("applications/{id:int}/status")]
    public async Task<IActionResult> SetStatus(int id, [FromBody] StatusInput input)
    {
        var status = (input.Status ?? "").Trim().ToLowerInvariant();
        if (!JobStatuses.All.Contains(status)) return Bad("Unknown status.");
        var existing = await FindApplication(id);
        if (existing is null) return Missing("Application");
        var applied = existing.AppliedDate ?? (status == "applied" ? UserDay.Today(input.Today) : null);
        var now = Now();
        await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""JobApplications"" SET ""Status""={status}, ""AppliedDate""={applied}, ""UpdatedAt""={now} WHERE ""Id""={id} AND ""UserId""={UserId}");
        var moved = (await FindApplication(id))!;
        await _upcoming.WriteAsync(moved);
        return Ok(moved);
    }

    [HttpDelete("applications/{id:int}")]
    public async Task<IActionResult> DeleteApplication(int id)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""JobApplications"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        if (n == 0) return Missing("Application");
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""JobPractice"" WHERE ""ApplicationId""={id} AND ""UserId""={UserId}");
        await _upcoming.RemoveAsync(id);
        return Ok(new { message = "Deleted." });
    }

    // ═══════════════════════════ Interview practice ═══════════════════════════

    internal const string QuestionsSystem = """
        You are an interview coach. From the job ad and the candidate's CV, write the questions this candidate is most likely to be asked.
        Mix categories: "behavioural" (tell me about a time…), "technical" (the skills the ad asks for), "motivation" (why this role/company).
        Return ONLY JSON, no fences: {"questions":[{"category":"behavioural|technical|motivation","question":"...","why":"one line: what the interviewer is testing"}]}
        Give 8 questions.
        """;

    internal const string FeedbackSystem = """
        You are an interview coach giving feedback on one spoken or written answer.
        Judge: structure (situation, task, action, result — is each present?), specifics (concrete detail vs vague), length (too short / about right / too long for a spoken answer of 1–2 minutes), relevance to the question and role.
        Then write a stronger example answer built ONLY from what the candidate said and facts in their CV. Never add experience, employers, numbers or results they didn't give; where a result is missing, write "[your result here]" instead of inventing one.
        Return ONLY JSON, no fences:
        {"situation":{"present":true,"note":"..."},"task":{"present":true,"note":"..."},"action":{"present":true,"note":"..."},"result":{"present":false,"note":"..."},
         "specifics":"...","length":"...","relevance":"...","overall":"two sentences","strongerAnswer":"..."}
        """;

    private sealed class FeedbackReply
    {
        public StarPart Situation { get; set; } = new();
        public StarPart Task { get; set; } = new();
        public StarPart Action { get; set; } = new();
        public StarPart Result { get; set; } = new();
        public string Specifics { get; set; } = "";
        public string Length { get; set; } = "";
        public string Relevance { get; set; } = "";
        public string Overall { get; set; } = "";
        public string StrongerAnswer { get; set; } = "";
    }

    private static object View(PracticeRow r) => new
    {
        r.Id, r.ApplicationId, r.CreatedAt, r.UpdatedAt,
        questions = JsonSerializer.Deserialize<List<PracticeQuestion>>(r.ItemsJson, Json) ?? [],
    };

    [HttpGet("applications/{id:int}/practice")]
    public async Task<IActionResult> ListPractice(int id)
    {
        if (await FindApplication(id) is null) return Missing("Application");
        var rows = await _db.Database.SqlQuery<PracticeRow>($@"SELECT ""Id"", ""ApplicationId"", ""ItemsJson"", ""CreatedAt"", ""UpdatedAt"" FROM ""JobPractice"" WHERE ""ApplicationId""={id} AND ""UserId""={UserId} ORDER BY ""Id"" DESC").ToListAsync();
        return Ok(rows.Select(View));
    }

    [HttpPost("applications/{id:int}/practice")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> StartPractice(int id, [FromBody] PracticeInput? input, CancellationToken ct)
    {
        var app = await FindApplication(id);
        if (app is null) return Missing("Application");
        var cv = await FindCv(input?.CvId ?? app.CvId ?? 0);
        var ad = await FindAd(input?.AdId ?? app.AdId ?? 0);
        var prompt = new StringBuilder($"ROLE: {app.Role} at {app.Company}\n");
        prompt.Append(ad is null ? "JOB AD: (not saved — infer from the role)\n" : $"JOB AD:\n<<<\n{ad.Body}\n>>>\n");
        prompt.Append(cv is null ? "CV: (not given)\n" : $"CV:\n<<<\n{cv.Body}\n>>>\n");
        if (!string.IsNullOrWhiteSpace(app.Notes)) prompt.Append($"NOTES: {app.Notes}\n");

        if (!_ai.IsAvailable) return AiUnavailable();
        string raw;
        try { raw = await _ai.CompleteAsync(QuestionsSystem, prompt.ToString(), 1500, ct); }
        catch (UserFacingException ex) { return StatusCode(502, new { message = ex.Message }); }
        if (!LlmJson.TryParse<QuestionsReply>(raw, out var reply))
            return StatusCode(502, new { message = "The AI's answer couldn't be read. Try again." });
        var questions = reply.Questions.Where(q => !string.IsNullOrWhiteSpace(q.Question)).Take(12).Select(q => new PracticeQuestion
        {
            Category = q.Category?.ToLowerInvariant() is "technical" or "motivation" ? q.Category.ToLowerInvariant() : "behavioural",
            Question = Cap(q.Question, 500),
            Why = Cap(q.Why, 300),
        }).ToList();
        if (questions.Count == 0) return StatusCode(502, new { message = "The AI didn't suggest any questions. Try again." });

        var json = JsonSerializer.Serialize(questions, Json);
        var now = Now();
        var row = (await _db.Database.SqlQuery<PracticeRow>($@"INSERT INTO ""JobPractice"" (""UserId"", ""ApplicationId"", ""ItemsJson"", ""CreatedAt"", ""UpdatedAt"")
            VALUES ({UserId}, {id}, {json}, {now}, {now}) RETURNING ""Id"", ""ApplicationId"", ""ItemsJson"", ""CreatedAt"", ""UpdatedAt""").ToListAsync(ct)).First();
        return Ok(View(row));
    }

    [HttpPost("practice/{sessionId:int}/answer")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Answer(int sessionId, [FromBody] AnswerInput input, CancellationToken ct)
    {
        var session = (await _db.Database.SqlQuery<PracticeRow>($@"SELECT ""Id"", ""ApplicationId"", ""ItemsJson"", ""CreatedAt"", ""UpdatedAt"" FROM ""JobPractice"" WHERE ""Id""={sessionId} AND ""UserId""={UserId}").ToListAsync(ct)).FirstOrDefault();
        if (session is null) return Missing("Practice session");
        var questions = JsonSerializer.Deserialize<List<PracticeQuestion>>(session.ItemsJson, Json) ?? [];
        if (input.Index < 0 || input.Index >= questions.Count) return Bad("Unknown question.");
        var answer = Cap(input.Answer, 8000);
        if (answer.Length < 10) return Bad("Give a longer answer first.");
        var q = questions[input.Index];
        var app = await FindApplication(session.ApplicationId);
        var cv = app?.CvId is int cvId ? await FindCv(cvId) : null;

        if (!_ai.IsAvailable) return AiUnavailable();
        string raw;
        try
        {
            raw = await _ai.CompleteAsync(FeedbackSystem,
                $"ROLE: {app?.Role} at {app?.Company}\nQUESTION ({q.Category}): {q.Question}\nCANDIDATE'S ANSWER:\n<<<\n{answer}\n>>>\nCV:\n<<<\n{cv?.Body ?? "(not given)"}\n>>>", 1500, ct);
        }
        catch (UserFacingException ex) { return StatusCode(502, new { message = ex.Message }); }
        if (!LlmJson.TryParse<FeedbackReply>(raw, out var fb))
            return StatusCode(502, new { message = "The AI's answer couldn't be read. Try again." });

        var words = answer.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        q.Attempts.Add(new PracticeAttempt
        {
            Answer = answer, Words = words, At = Now(),
            Feedback = new AnswerFeedback
            {
                Situation = Part(fb.Situation), Task = Part(fb.Task), Action = Part(fb.Action), Result = Part(fb.Result),
                Specifics = Cap(fb.Specifics, 800), Length = Cap(fb.Length, 400), Relevance = Cap(fb.Relevance, 800),
                Overall = Cap(fb.Overall, 800), StrongerAnswer = Cap(fb.StrongerAnswer, 4000),
            },
        });
        if (q.Attempts.Count > 10) q.Attempts.RemoveAt(0);
        var json = JsonSerializer.Serialize(questions, Json);
        var now = Now();
        await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""JobPractice"" SET ""ItemsJson""={json}, ""UpdatedAt""={now} WHERE ""Id""={sessionId} AND ""UserId""={UserId}", ct);
        session.ItemsJson = json;
        session.UpdatedAt = now;
        return Ok(View(session));

        static StarPart Part(StarPart? p) => new() { Present = p?.Present ?? false, Note = Cap(p?.Note, 400) };
    }

    [HttpDelete("practice/{sessionId:int}")]
    public async Task<IActionResult> DeletePractice(int sessionId)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""JobPractice"" WHERE ""Id""={sessionId} AND ""UserId""={UserId}");
        return n == 0 ? Missing("Practice session") : Ok(new { message = "Deleted." });
    }

    // ═══════════════════════════ Voice ═══════════════════════════

    private const long MaxAudioBytes = 24 * 1024 * 1024;
    private static readonly string[] AudioExtensions = [".webm", ".ogg", ".m4a", ".mp4", ".mp3", ".wav", ".mpeg", ".mpga"];

    /// <summary>A spoken practice answer to text. The audio is transcribed in memory and never stored.</summary>
    [HttpPost("transcribe")]
    [EnableRateLimiting("ai-generation")]
    [RequestSizeLimit(MaxAudioBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxAudioBytes + 64 * 1024)]
    public async Task<IActionResult> Transcribe(IFormFile? audio, [FromServices] Transcriber voice, CancellationToken ct)
    {
        if (!voice.IsAvailable) return StatusCode(503, new { message = Transcriber.NotSetUp, voiceUnavailable = true });
        if (audio is null || audio.Length == 0) return Bad("No audio was received.");
        if (audio.Length > MaxAudioBytes) return Bad("That recording is too long. Keep answers under about ten minutes.");
        var ext = Path.GetExtension(audio.FileName).ToLowerInvariant();
        if (ext.Length == 0) ext = ".webm";
        if (!AudioExtensions.Contains(ext)) return Bad("That audio format isn't supported.");
        try
        {
            await using var stream = audio.OpenReadStream();
            var text = await voice.TranscribeAsync(stream, "answer" + ext, ct);
            return Ok(new { text });
        }
        catch (UserFacingException ex) { return StatusCode(502, new { message = ex.Message }); }
    }

    private IActionResult AiUnavailable() => StatusCode(503, new { message = AiClient.NotSetUp, aiUnavailable = true });
}
