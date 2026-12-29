using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using PdfAI.API.Services;
using PdfAI.API.Services.Ocr;

namespace PdfAI.API.Controllers;

[Route("api/pdf")]
public class PdfToolsController : PdfBaseController
{
    private const string PdfType = "application/pdf";
    private const string ZipType = "application/zip";

    private readonly PdfToolkitService _toolkit;
    private readonly PdfProcessingService _pdf;
    private readonly ILogger<PdfToolsController> _logger;

    public PdfToolsController(PdfToolkitService toolkit, PdfProcessingService pdf, ILogger<PdfToolsController> logger)
    {
        _toolkit = toolkit;
        _pdf = pdf;
        _logger = logger;
    }

    /// <summary>Returns the pages, paragraphs, tables and pictures of a PDF, Office, HTML, Markdown, text or image file as JSON.</summary>
    /// <param name="file">The document.</param>
    /// <param name="includeImages">Include picture data as base64. Pictures can make the response large.</param>
    /// <param name="languages">OCR languages as Tesseract codes joined with +, such as eng+deu. Defaults to Ocr:Languages.</param>
    /// <param name="engine">tesseract, or paddle when the OCR service is running. Defaults to Ocr:Engine.</param>
    /// <param name="tables">none, structure or vl, the layout model that finds tables on scanned pages. Defaults to Ocr:Tables.</param>
    [HttpPost("any-to-json")]
    public Task<IActionResult> ToJson(
        IFormFile file,
        [FromForm] bool includeImages = false,
        [FromForm] string? languages = null,
        [FromForm] string? engine = null,
        [FromForm] string? tables = null) => Run(async () =>
        Ok(await _pdf.ConvertToStructuredData(file.FileName, await ReadBytes(file), includeImages, new OcrOverrides(engine, languages, tables), HttpContext.RequestAborted)));

    /// <summary>Converts a PDF, Office, HTML, Markdown, text or image file to PDF, based on its file name.</summary>
    [HttpPost("any-to-pdf")]
    public Task<IActionResult> ToPdf(IFormFile file) => Run(async () =>
        File(await _pdf.ConvertAnyToPdf(file.FileName, await ReadBytes(file), HttpContext.RequestAborted), PdfType, OutputName(file, ".pdf")));

    [HttpPost("organize")]
    public Task<IActionResult> Organize(IFormFile file, [FromForm] string? pages) => Run(async () =>
        File(_toolkit.OrganizePages(await ReadBytes(file), pages), PdfType, OutputName(file, ".pdf")));

    [HttpPost("remove-pages")]
    public Task<IActionResult> RemovePages(IFormFile file, [FromForm] string? pages) => Run(async () =>
        File(_toolkit.RemovePages(await ReadBytes(file), pages), PdfType, OutputName(file, ".pdf")));

    [HttpPost("split/ranges")]
    public Task<IActionResult> SplitRanges(IFormFile file, [FromForm] string? ranges = null, [FromForm] int? everyPages = null) => Run(async () =>
        File(_toolkit.SplitIntoFiles(await ReadBytes(file), ranges, everyPages), ZipType, OutputName(file, ".zip")));

    /// <param name="file">The PDF.</param>
    /// <param name="languages">OCR languages as Tesseract codes joined with +, such as eng+deu. Defaults to Ocr:Languages.</param>
    /// <param name="engine">tesseract, or paddle when the OCR service is running. Defaults to Ocr:Engine.</param>
    [HttpPost("searchable")]
    public Task<IActionResult> Searchable(IFormFile file, [FromForm] string? languages = null, [FromForm] string? engine = null) => Run(async () =>
    {
        var result = await _toolkit.MakeSearchableAsync(await ReadBytes(file), new OcrOverrides(engine, languages), HttpContext.RequestAborted);
        Response.Headers["X-Ocr-Page-Count"] = result.OcrPages.ToString();
        return File(result.Pdf, PdfType, OutputName(file, ".pdf"));
    });

    [HttpPost("redact")]
    public Task<IActionResult> Redact(IFormFile file, [FromForm] List<string> terms, [FromForm] bool matchCase = false) => Run(async () =>
    {
        var result = await _toolkit.RedactAsync(await ReadBytes(file), terms, matchCase, HttpContext.RequestAborted);
        Response.Headers["X-Redacted-Word-Count"] = result.RedactedWords.ToString();
        Response.Headers["X-Redacted-Page-Count"] = result.RedactedPages.ToString();
        return File(result.Pdf, PdfType, OutputName(file, ".pdf"));
    });

    [HttpPost("metadata")]
    public Task<IActionResult> Metadata(IFormFile file) => Run(async () =>
        Ok(_toolkit.ReadMetadata(await ReadBytes(file))));

    [HttpPost("metadata/update")]
    public Task<IActionResult> UpdateMetadata(
        IFormFile file,
        [FromForm] string? title = null,
        [FromForm] string? author = null,
        [FromForm] string? subject = null,
        [FromForm] string? keywords = null,
        [FromForm] bool clear = false) => Run(async () =>
        File(_toolkit.UpdateMetadata(await ReadBytes(file), title, author, subject, keywords, clear), PdfType, OutputName(file, ".pdf")));

    [HttpPost("extract-images")]
    public Task<IActionResult> ExtractImages(IFormFile file) => Run(async () =>
        File(_toolkit.ExtractImages(await ReadBytes(file)), ZipType, OutputName(file, ".zip")));

    [HttpPost("stamp-image")]
    public Task<IActionResult> StampImage(
        IFormFile file,
        IFormFile image,
        [FromForm] double x,
        [FromForm] double y,
        [FromForm] double width,
        [FromForm] string? pages = null) => Run(async () =>
        File(_toolkit.StampImage(await ReadBytes(file), await ReadBytes(image), x, y, width, pages), PdfType, OutputName(file, ".pdf")));

    [HttpPost("crop")]
    public Task<IActionResult> Crop(
        IFormFile file,
        [FromForm] double left = 0,
        [FromForm] double right = 0,
        [FromForm] double top = 0,
        [FromForm] double bottom = 0,
        [FromForm] string? pages = null) => Run(async () =>
        File(_toolkit.CropPages(await ReadBytes(file), left, right, top, bottom, pages), PdfType, OutputName(file, ".pdf")));

    [HttpPost("forms")]
    public Task<IActionResult> Forms(IFormFile file) => Run(async () =>
        Ok(_toolkit.ListFormFields(await ReadBytes(file))));

    /// <param name="values">A JSON object of field names and values, for example {"name":"Ada","agree":"true"}.</param>
    [HttpPost("forms/fill")]
    public Task<IActionResult> FillForm(IFormFile file, [FromForm] string values, [FromForm] bool flatten = false) => Run(async () =>
    {
        var parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(values)
            ?? throw new ArgumentException("values must be a JSON object of field names and values.");
        var fields = parsed.ToDictionary(entry => entry.Key, entry => entry.Value.ValueKind == JsonValueKind.String ? entry.Value.GetString()! : entry.Value.GetRawText());
        return File(await _toolkit.FillFormAsync(await ReadBytes(file), fields, flatten, HttpContext.RequestAborted), PdfType, OutputName(file, ".pdf"));
    });

    private async Task<IActionResult> Run(Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (NoRedactionMatchException ex)
        {
            return UnprocessableEntity(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PDF tool failed");
            return BadRequest(new { error = ClientErrors.Message(ex) });
        }
    }
}
