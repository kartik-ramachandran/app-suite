using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ContractExplainer.Api.Data;
using ContractExplainer.Api.Services;

namespace ContractExplainer.Api.Features;

/// <summary>
/// Contract explainer. At upload the user chooses: keep the contract (file,
/// text and analysis, deletable at any time) or analyse without keeping, in
/// which case nothing is written to the database at all.
/// </summary>
[ApiController]
[Authorize]
[Route("api/contracts")]
public sealed class ContractsController : ControllerBase
{
    public const long MaxUploadBytes = 10 * 1024 * 1024;
    public const string Disclaimer = "This explains the document in plain language. It is not legal advice.";
    private static readonly string[] DateKinds = ["start", "end", "renewal", "payment", "notice", "other"];

    private readonly AppDbContext _db;
    private readonly ContractReader _reader;
    private readonly ContractAnalyzer _analyzer;
    private readonly ILogger<ContractsController> _logger;
    private readonly AtriumUpcoming _upcoming;

    public ContractsController(AppDbContext db, ContractReader reader, ContractAnalyzer analyzer, AtriumUpcoming upcoming, ILogger<ContractsController> logger)
    {
        _upcoming = upcoming;
        _db = db;
        _reader = reader;
        _analyzer = analyzer;
        _logger = logger;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private static string Now() => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
    private IActionResult Bad(string message) => BadRequest(new { message });
    private IActionResult Missing(string what) => NotFound(new { message = $"{what} not found." });

    private const string AiMissing = "AI isn't set up, so the contract can't be explained yet. Add a provider in Atrium's AI settings (Claude, Azure OpenAI, OpenAI or a local Ollama model). A kept contract can be explained later.";

    /// <summary>Whether AI is set up here, so the page can say so before an upload.</summary>
    [HttpGet("status")]
    public IActionResult Status([FromServices] AiClient ai) => Ok(new { ai = ai.IsAvailable, aiMessage = AiMissing });

    [HttpPost("analyze")]
    [EnableRateLimiting("ai-generation")]
    [RequestSizeLimit(MaxUploadBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes + 64 * 1024)]
    public async Task<IActionResult> Analyze(IFormFile? file, [FromForm] bool keep, [FromForm] string? title, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return Bad("Choose a PDF or Word (.docx) file.");
        if (file.Length > MaxUploadBytes) return Bad("That file is over 10 MB.");
        var fileName = Path.GetFileName(file.FileName);
        if (fileName.Length > 200) fileName = fileName[^200..];
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is not (".pdf" or ".docx")) return Bad("Upload a PDF or a Word .docx file.");

        await using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();

        ContractReader.ReadResult read;
        try { read = await _reader.ReadAsync(bytes, fileName, ct); }
        catch (UserFacingException ex) { return Bad(ex.Message); }
        if (read.Text.Trim().Length < 50) return Bad("Almost no text could be read from that file.");

        var name = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(fileName) : title.Trim();
        if (name.Length > 160) name = name[..160];

        if (!keep)
        {
            // Nothing below writes to the database.
            ContractAnalysis? analysis;
            try { analysis = await _analyzer.AnalyseAsync(read.Text, ct); }
            catch (UserFacingException ex) { return StatusCode(502, new { message = ex.Message }); }
            if (analysis is null) return StatusCode(503, new { message = AiMissing, aiUnavailable = true });
            return Ok(new
            {
                id = (int?)null, kept = false, title = name, fileName, analysis.ContractType, textFromImages = read.FromImages,
                read.PagesSkipped, text = read.Text, analysis, analysisError = (string?)null,
                dates = analysis.KeyDates.Where(d => d.Date != null).Select(d => new { id = (int?)null, d.Label, d.Kind, d.Date, confirmed = false, d.Computed, d.Rule }),
                createdAt = Now(), disclaimer = Disclaimer,
            });
        }

        var now = Now();
        var data = Convert.ToBase64String(bytes);
        var fromImages = read.FromImages ? 1 : 0;
        var id = (await _db.Database.SqlQuery<ContractListRow>($@"INSERT INTO ""Contracts"" (""UserId"", ""Title"", ""FileName"", ""Body"", ""TextFromImages"", ""FileData"", ""CreatedAt"")
            VALUES ({UserId}, {name}, {fileName}, {read.Text}, {fromImages}, {data}, {now})
            RETURNING ""Id"", ""Title"", ""FileName"", ""ContractType"", ""TextFromImages"", 0 AS ""Analysed"", ""CreatedAt""").ToListAsync(ct)).First().Id;

        string? error = null;
        try
        {
            var analysis = await _analyzer.AnalyseAsync(read.Text, ct);
            if (analysis is null) error = AiMissing;
            else await SaveAnalysis(id, analysis, ct);
        }
        catch (UserFacingException ex)
        {
            _logger.LogWarning(ex, "Contract analysis failed; the contract is kept");
            error = ex.Message + " The contract is saved; try the analysis again later.";
        }
        return await View(id, error, read.PagesSkipped);
    }

    /// <summary>Store the analysis and its dates. Dates the user confirmed or added are kept; the rest are replaced.</summary>
    private async Task SaveAnalysis(int id, ContractAnalysis analysis, CancellationToken ct)
    {
        var json = ContractAnalyzer.Serialize(analysis);
        var type = string.IsNullOrWhiteSpace(analysis.ContractType) ? null : analysis.ContractType;
        await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""Contracts"" SET ""AnalysisJson""={json}, ""ContractType""={type} WHERE ""Id""={id} AND ""UserId""={UserId}", ct);
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""ContractDates"" WHERE ""ContractId""={id} AND ""UserId""={UserId} AND ""Confirmed""=0 AND ""Computed""<>2", ct);
        var existing = await Dates(id);
        var now = Now();
        foreach (var d in analysis.KeyDates.Where(d => d.Date != null))
        {
            if (existing.Any(e => e.Date == d.Date && e.Label == d.Label)) continue;
            var computed = d.Computed ? 1 : 0;
            await _db.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO ""ContractDates"" (""UserId"", ""ContractId"", ""Label"", ""Kind"", ""Date"", ""Confirmed"", ""Computed"", ""Rule"", ""CreatedAt"")
                VALUES ({UserId}, {id}, {d.Label}, {d.Kind}, {d.Date}, {0}, {computed}, {d.Rule}, {now})", ct);
        }
        await SyncUpcoming(id);
    }

    public const string UpcomingSource = "contract-explainer";

    /// <summary>Rewrite this contract's rows in AtriumUpcoming: its confirmed dates only.</summary>
    private async Task SyncUpcoming(int id)
    {
        var c = await Find(id);
        var items = c is null ? [] : (await Dates(id)).Where(d => d.Confirmed == 1)
            .Select(d => new UpcomingItem(d.Label, d.Kind == "notice" ? $"{c.Title} · notice deadline" : c.Title, d.Date, $"/contracts/{id}"))
            .ToList();
        await _upcoming.ReplaceAsync(UpcomingSource, id.ToString(CultureInfo.InvariantCulture), items);
    }

    private Task<List<ContractDateRow>> Dates(int contractId) =>
        _db.Database.SqlQuery<ContractDateRow>($@"SELECT ""Id"", ""ContractId"", ""Label"", ""Kind"", ""Date"", ""Confirmed"", ""Computed"", ""Rule"" FROM ""ContractDates""
            WHERE ""ContractId""={contractId} AND ""UserId""={UserId} ORDER BY ""Date"", ""Id""").ToListAsync();

    private async Task<ContractRow?> Find(int id) =>
        (await _db.Database.SqlQuery<ContractRow>($@"SELECT ""Id"", ""Title"", ""FileName"", ""ContractType"", ""Body"", ""TextFromImages"", ""AnalysisJson"", ""CreatedAt""
            FROM ""Contracts"" WHERE ""Id""={id} AND ""UserId""={UserId}").ToListAsync()).FirstOrDefault();

    private async Task<IActionResult> View(int id, string? analysisError = null, int pagesSkipped = 0)
    {
        var c = await Find(id);
        if (c is null) return Missing("Contract");
        var analysis = ContractAnalyzer.Deserialize(c.AnalysisJson);
        var dates = await Dates(id);
        return Ok(new
        {
            id = (int?)c.Id, kept = true, c.Title, c.FileName, c.ContractType, textFromImages = c.TextFromImages == 1, pagesSkipped,
            text = c.Body, analysis, analysisError,
            dates = dates.Select(d => new { id = (int?)d.Id, d.Label, d.Kind, d.Date, confirmed = d.Confirmed == 1, computed = d.Computed == 1, manual = d.Computed == 2, d.Rule }),
            c.CreatedAt, disclaimer = Disclaimer,
        });
    }

    [HttpGet]
    public async Task<IActionResult> List() =>
        Ok(await _db.Database.SqlQuery<ContractListRow>($@"SELECT ""Id"", ""Title"", ""FileName"", ""ContractType"", ""TextFromImages"",
                CASE WHEN ""AnalysisJson"" IS NULL THEN 0 ELSE 1 END AS ""Analysed"", ""CreatedAt""
            FROM ""Contracts"" WHERE ""UserId""={UserId} ORDER BY ""Id"" DESC").ToListAsync());

    [HttpGet("{id:int}")]
    public Task<IActionResult> Get(int id) => View(id);

    /// <summary>The original file, for the signed-in owner.</summary>
    [HttpGet("{id:int}/file")]
    public async Task<IActionResult> GetFile(int id)
    {
        var row = (await _db.Database.SqlQuery<ContractFileRow>($@"SELECT ""FileName"", ""FileData"" FROM ""Contracts"" WHERE ""Id""={id} AND ""UserId""={UserId}").ToListAsync()).FirstOrDefault();
        if (row is null) return Missing("Contract");
        var type = row.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "application/pdf" : "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
        return File(Convert.FromBase64String(row.FileData), type, row.FileName);
    }

    /// <summary>Run the analysis again on a kept contract (e.g. once AI has been set up).</summary>
    [HttpPost("{id:int}/analyze")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Reanalyze(int id, CancellationToken ct)
    {
        var c = await Find(id);
        if (c is null) return Missing("Contract");
        ContractAnalysis? analysis;
        try { analysis = await _analyzer.AnalyseAsync(c.Body, ct); }
        catch (UserFacingException ex) { return StatusCode(502, new { message = ex.Message }); }
        if (analysis is null) return StatusCode(503, new { message = AiMissing, aiUnavailable = true });
        await SaveAnalysis(id, analysis, ct);
        return await View(id);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""Contracts"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        if (n == 0) return Missing("Contract");
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""ContractDates"" WHERE ""ContractId""={id} AND ""UserId""={UserId}");
        await SyncUpcoming(id);
        return Ok(new { message = "The contract, its file and its analysis are deleted." });
    }

    // ── Dates: confirm, correct, add, remove ──

    private static string? ValidDate(string? s) =>
        DateTime.TryParseExact(s?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("yyyy-MM-dd") : null;

    [HttpPost("{id:int}/dates")]
    public async Task<IActionResult> AddDate(int id, [FromBody] DateInput input)
    {
        if (await Find(id) is null) return Missing("Contract");
        var date = ValidDate(input.Date);
        if (date is null) return Bad("Date must be yyyy-MM-dd.");
        var label = (input.Label ?? "").Trim();
        if (label.Length is 0 or > 160) return Bad("Give the date a label (up to 160 characters).");
        var kind = DateKinds.Contains(input.Kind) ? input.Kind! : "other";
        var confirmed = input.Confirmed == false ? 0 : 1;
        var now = Now();
        await _db.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO ""ContractDates"" (""UserId"", ""ContractId"", ""Label"", ""Kind"", ""Date"", ""Confirmed"", ""Computed"", ""CreatedAt"")
            VALUES ({UserId}, {id}, {label}, {kind}, {date}, {confirmed}, {2}, {now})");
        await SyncUpcoming(id);
        return await View(id);
    }

    [HttpPut("{id:int}/dates/{dateId:int}")]
    public async Task<IActionResult> UpdateDate(int id, int dateId, [FromBody] DateInput input)
    {
        var existing = (await Dates(id)).FirstOrDefault(d => d.Id == dateId);
        if (existing is null) return Missing("Date");
        var date = input.Date is null ? existing.Date : ValidDate(input.Date);
        if (date is null) return Bad("Date must be yyyy-MM-dd.");
        var label = string.IsNullOrWhiteSpace(input.Label) ? existing.Label : input.Label.Trim();
        if (label.Length > 160) return Bad("Labels are limited to 160 characters.");
        var confirmed = (input.Confirmed ?? existing.Confirmed == 1) ? 1 : 0;
        await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""ContractDates"" SET ""Label""={label}, ""Date""={date}, ""Confirmed""={confirmed}
            WHERE ""Id""={dateId} AND ""ContractId""={id} AND ""UserId""={UserId}");
        await SyncUpcoming(id);
        return await View(id);
    }

    [HttpDelete("{id:int}/dates/{dateId:int}")]
    public async Task<IActionResult> DeleteDate(int id, int dateId)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""ContractDates"" WHERE ""Id""={dateId} AND ""ContractId""={id} AND ""UserId""={UserId}");
        if (n == 0) return Missing("Date");
        await SyncUpcoming(id);
        return await View(id);
    }
}
