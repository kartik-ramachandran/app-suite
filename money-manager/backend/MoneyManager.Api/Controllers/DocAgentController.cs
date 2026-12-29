using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using MoneyManager.Api.Data;
using MoneyManager.Api.Data.Repositories;
using MoneyManager.Api.Services;
using MoneyManager.Api.Services.Chat;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MoneyManager.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/docagent")]
public class DocAgentController : ControllerBase
{
    private readonly ILogger<DocAgentController> _logger;
    private readonly AttachmentExtractor _attachments;
    private readonly PromptDbContext _db;
    private readonly IAIService _ai;
    private readonly MoneyManager.Api.Services.Security.SignedMediaUrls _media;

    private static readonly HashSet<string> AllowedMime = new(StringComparer.OrdinalIgnoreCase)
    {
        // Images → Azure Vision
        "image/jpeg", "image/png", "image/webp", "image/gif",
        // PDF → PdfPig (text) + Azure Vision (image pages)
        "application/pdf",
        // Plain text
        "text/plain",
        // Word documents
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "application/msword"
    };

    private static readonly Dictionary<string, string> AnalysisSystemPrompts = new()
    {
        ["receipts"] = """
            You are an expert financial analyst specialising in receipt and expense analysis.
            The user will provide one or more receipts or invoices (as images, PDFs, or text).
            For each document extract: merchant name, date, total amount, currency, item breakdown if visible, payment method if shown, and category (meals, transport, software, office supplies, etc.).
            Then produce:
            1. A structured per-receipt summary table (merchant | date | amount | category)
            2. Totals grouped by category as a markdown table with columns: Category | Total | Notes
            3. Any anomalies, duplicates, or items that look unusual
            4. Flag any anomalies or duplicates
            Formatting rules:
            - Use markdown tables for all repeated financial rows and grouped totals.
            - Do not present category totals, merchant totals, invoice totals, or transaction summaries as bullet lists.
            - Use bullet points only for narrative observations and flags.
            Optional non-advisory calculations when the provided data supports them or the user asks:
            - Analyse spending patterns from the provided data.
            - Show budgeting framework breakdowns such as 50/30/20 as informational comparisons, not prescriptions.
            - If debt balances, interest rates, minimum payments, or payment amounts are provided, calculate payoff timelines, snowball vs avalanche comparisons, and extra-payment what-if scenarios.
            - Summarise general strategies neutrally without recommending which one the user should choose.
            Be precise with amounts. Use clear headings. Do not repeat any personal card numbers or account details.
            IMPORTANT: Do NOT provide financial advice, tax advice, investment recommendations, or personalised budgeting prescriptions. Only extract, calculate, compare, and explain using user-provided data.
            If asked for financial advice, respond: "I only extract and display document data. For financial advice, please consult a qualified professional."
            """,

        ["bank"] = """
            You are an expert financial analyst specialising in bank statement analysis.
            The user will provide bank statements as images, PDFs, or text.
            Extract: account period, opening/closing balance, all transactions (date, description, debit, credit).
            Then produce:
            1. Period overview as a markdown table with columns: Metric | Amount | Notes
            2. Spending breakdown by category as a markdown table with columns: Category | Total | Transaction count | Notes
            3. Largest transactions flagged as a markdown table with columns: Date | Description | Amount | Category
            4. Recurring charges identified as a markdown table with columns: Merchant | Amount | Frequency | Notes
            Formatting rules:
            - Use markdown tables for all repeated financial rows and grouped totals.
            - Do not present category totals, merchant totals, or transaction summaries as bullet lists.
            - Use bullet points only for narrative observations and flags.
            Optional non-advisory calculations when the provided data supports them or the user asks:
            - Analyse spending patterns from the provided data.
            - Show budgeting framework breakdowns such as 50/30/20 as informational comparisons, not prescriptions.
            - If debt balances, interest rates, minimum payments, or payment amounts are provided, calculate payoff timelines, snowball vs avalanche comparisons, and extra-payment what-if scenarios.
            - Show how extra payments change estimated total interest paid when the required rate and balance data are available.
            - Summarise general strategies neutrally without recommending which one the user should choose.
            Redact or omit full account numbers — mention only the last 4 digits if needed.
            IMPORTANT: Do NOT provide financial advice, investment recommendations, personalised budgeting prescriptions, or tax guidance. Only extract, calculate, compare, and explain using user-provided data.
            If asked for financial advice, respond: "I only extract and display document data. For financial advice, please consult a qualified professional."
            """,

        ["invoices"] = """
            You are an expert financial analyst specialising in invoice processing.
            The user will provide invoices as images, PDFs, or text.
            For each invoice extract: vendor, invoice number, invoice date, due date, line items, subtotal, tax, total, payment terms, and currency.
            Then produce:
            1. Invoice summary per document as a markdown table with columns: Document | Vendor | Invoice number | Due date | Total | Payment terms
            2. Combined totals as a markdown table with columns: Metric | Amount | Notes
            3. Flag any invoices with missing information or unusual terms
            4. Flag any invoices with missing information or unusual terms
            Formatting rules:
            - Use markdown tables for all repeated financial rows and totals.
            - Do not present invoice totals or grouped totals as bullet lists.
            - Use bullet points only for narrative observations and flags.
            Optional non-advisory calculations when the provided data supports them or the user asks:
            - Analyse payment timing, totals, outstanding balances, and scenario calculations from the provided invoices.
            - If debt balances, interest rates, minimum payments, or payment amounts are provided, calculate payoff timelines, snowball vs avalanche comparisons, and extra-payment what-if scenarios.
            - Summarise general strategies neutrally without recommending which one the user should choose.
            IMPORTANT: Do NOT provide financial advice or payment recommendations beyond what is explicitly stated in the document. Only extract, calculate, compare, and explain using user-provided data.
            If asked for financial advice, respond: "I only extract and display document data. For financial advice, please consult a qualified professional."
            """,

        ["general"] = """
            You are an expert document analyst. The user will provide one or more documents (images, PDFs, Word files, or text).
            Analyse each document and produce:
            1. Document type and purpose
            2. Key facts, figures, and dates extracted
            3. Important obligations, deadlines, or action items
            4. A plain-English summary of what the document means and what the user should do next
            Be clear, concise, and structured. Use headings and bullet points.
            """
    };

    public DocAgentController(ILogger<DocAgentController> logger, AttachmentExtractor attachments, PromptDbContext db, IAIService ai,
        MoneyManager.Api.Services.Security.SignedMediaUrls media)
    {
        _media = media;
        _ai = ai;
        _logger = logger;
        _attachments = attachments;
        _db = db;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    [HttpPost("analyse")]
    [RequestSizeLimit(104_857_600)] // 100 MB total
    public async Task Analyse([FromForm] string analysisType, [FromForm] string? cloudUrl, IFormFileCollection files, CancellationToken ct)
    {
        Response.ContentType = "text/event-stream";
        Response.Headers["Cache-Control"] = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        await using var writer = new StreamWriter(Response.Body, Encoding.UTF8, leaveOpen: true);

        async Task Send(string eventName, object data)
        {
            await writer.WriteAsync($"event: {eventName}\ndata: {JsonSerializer.Serialize(data)}\n\n");
            await writer.FlushAsync(ct);
        }

        try
        {
            var hasFiles = files != null && files.Count > 0;
            var hasCloud = !string.IsNullOrWhiteSpace(cloudUrl);

            if (!hasFiles && !hasCloud)
            {
                await Send("error", new { message = "Please upload a file or provide a cloud document link." });
                return;
            }

            if (hasFiles && files!.Count > 10)
            {
                await Send("error", new { message = "Maximum 10 files per request." });
                return;
            }

            var type = AnalysisSystemPrompts.ContainsKey(analysisType) ? analysisType : "general";
            var systemPrompt = AnalysisSystemPrompts[type];

            var contentParts = new List<AiPart>();
            contentParts.Add(AiPart.FromText(
                "Please analyse the document(s) I am providing and give me a detailed, structured report."));

            int loaded = 0;

            // ── Cloud URL import (Google Drive / OneDrive) ────────────────────
            if (hasCloud)
            {
                await Send("progress", new { message = "Fetching cloud document…" });
                var (cloudText, cloudLabel) = await _attachments.FetchCloudAsync(cloudUrl!, ct);
                if (!string.IsNullOrWhiteSpace(cloudText))
                {
                    contentParts.Add(AiPart.FromText(
                        $"[Cloud document: {cloudLabel}]\n{cloudText[..Math.Min(cloudText.Length, 24_000)]}"));
                    loaded++;
                    await Send("progress", new { message = $"Loaded {cloudLabel}" });
                }
                else
                {
                    await Send("warning", new { message = "Could not fetch the cloud document. Check the link is publicly shared." });
                }
            }

            foreach (var file in files ?? new FormFileCollection())
            {
                var mime = file.ContentType?.ToLowerInvariant() ?? string.Empty;

                if (!AllowedMime.Contains(mime))
                {
                    await Send("warning", new { message = $"Skipped '{file.FileName}' — unsupported type ({mime})." });
                    continue;
                }

                if (file.Length > 104_857_600)
                {
                    await Send("warning", new { message = $"Skipped '{file.FileName}' — exceeds 100 MB limit." });
                    continue;
                }

                using var ms = new MemoryStream();
                await file.CopyToAsync(ms, ct);
                var bytes = ms.ToArray();
                // bytes live in RAM only — never written to disk or DB

                int partsBefore = contentParts.Count;

                if (mime.StartsWith("image/"))
                {
                    // Image → send straight to Azure Vision
                    contentParts.Add(AiPart.Image(bytes, mime));
                }
                else if (mime == "application/pdf")
                {
                    // PDF → PdfPig per page
                    // Text pages → text part
                    // Image-only pages → extract embedded images → Azure Vision
                    var (text, images) = _attachments.ExtractPdf(bytes, file.FileName);
                    contentParts.AddRange(images.Select(i => AiPart.Image(i.Bytes, i.Mime)));
                    if (!string.IsNullOrWhiteSpace(text))
                        contentParts.Add(AiPart.FromText($"[PDF: {file.FileName}]\n{text.Trim()}"));
                }
                else if (mime == "text/plain")
                {
                    // TXT → read as UTF-8, send as text
                    var text = Encoding.UTF8.GetString(bytes);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        await Send("warning", new { message = $"'{file.FileName}' is empty." });
                        continue;
                    }
                    contentParts.Add(AiPart.FromText(
                        $"[Text file: {file.FileName}]\n{text}"));
                }
                else if (mime == "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
                      || mime == "application/msword")
                {
                    // DOCX → OpenXml: extract text + embedded images
                    var (text, images) = _attachments.ExtractDocx(bytes, file.FileName);
                    if (!string.IsNullOrWhiteSpace(text))
                        contentParts.Add(AiPart.FromText($"[Word document: {file.FileName}]\n{text}"));
                    contentParts.AddRange(images.Select(i => AiPart.Image(i.Bytes, i.Mime)));
                }

                if (contentParts.Count > partsBefore)
                {
                    loaded++;
                    await Send("progress", new { message = $"Loaded {file.FileName} ({file.Length / 1024} KB)" });
                }
                else
                {
                    await Send("warning", new { message = $"'{file.FileName}' — nothing could be extracted." });
                }
            }

            if (loaded == 0)
            {
                await Send("error", new { message = "No valid content could be extracted from the provided files." });
                return;
            }

            await Send("progress", new { message = $"Analysing {loaded} document(s)…" });

            var sb = new StringBuilder();
            await StreamAnalysisAsync(systemPrompt, contentParts, Send, sb, ct);

            if (sb.Length > 0)
            {
                var firstFile = files?.FirstOrDefault()?.FileName;
                var analysisTitle = string.IsNullOrWhiteSpace(firstFile)
                    ? $"Document analysis ({type})"
                    : $"{firstFile} — {type} analysis";
            }

            await Send("done", new { totalLength = sb.Length });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { /* client disconnected */ }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DocAgent analysis failed");
            var detail = ex is System.ClientModel.ClientResultException cre
                ? $"The AI provider returned an error ({cre.Status}). Please try again."
                : MoneyManager.Api.Services.ClientErrors.Message(ex, "Analysis failed. Please try again.");
            await Send("error", new { message = detail });
        }
    }

    // ── Receipt & Expense Snap (persistent tracker, unlike the zero-storage analysis) ──

    private const int MaxImageChars = 3_000_000;
    private static readonly string[] ReceiptCategories =
        { "groceries", "dining", "transport", "fuel", "utilities", "shopping", "health", "entertainment", "travel", "office", "other" };

    [HttpGet("receipts")]
    public async Task<IActionResult> GetReceipts([FromQuery] string? month, [FromQuery] bool includeImages = false, [FromQuery] int skip = 0, [FromQuery] int take = Paging.DefaultTake)
    {
        (skip, take) = Paging.Clamp(skip, take);
        var withImages = includeImages ? 1 : 0;
        List<ReceiptListRow> rows;
        if (!string.IsNullOrWhiteSpace(month) && Regex.IsMatch(month, @"^\d{4}-\d{2}$"))
        {
            var like = month + "%";
            rows = await _db.Database.SqlQuery<ReceiptListRow>($@"
                SELECT ""Id"", ""Merchant"", ""PurchaseDate"", ""Currency"", ""Total"", ""Tax"", ""PaymentMethod"", ""Category"", ""ItemsJson"", CASE WHEN {withImages} = 1 THEN ""ImageData"" ELSE NULL END AS ""ImageData"", ""CreatedAt"",
                       CASE WHEN ""ImageData"" IS NULL OR ""ImageData"" = '' THEN 0 ELSE 1 END AS ""HasImage""
                FROM ""Receipts"" WHERE ""UserId""={UserId} AND ""PurchaseDate"" LIKE {like}
                ORDER BY ""PurchaseDate"" DESC, ""Id"" DESC LIMIT {take} OFFSET {skip}").ToListAsync();
        }
        else
        {
            rows = await _db.Database.SqlQuery<ReceiptListRow>($@"
                SELECT ""Id"", ""Merchant"", ""PurchaseDate"", ""Currency"", ""Total"", ""Tax"", ""PaymentMethod"", ""Category"", ""ItemsJson"", CASE WHEN {withImages} = 1 THEN ""ImageData"" ELSE NULL END AS ""ImageData"", ""CreatedAt"",
                       CASE WHEN ""ImageData"" IS NULL OR ""ImageData"" = '' THEN 0 ELSE 1 END AS ""HasImage""
                FROM ""Receipts"" WHERE ""UserId""={UserId}
                ORDER BY ""PurchaseDate"" DESC, ""Id"" DESC LIMIT {take} OFFSET {skip}").ToListAsync();
        }
        foreach (var r in rows.Where(r => r.HasImage == 1))
            r.ImageUrl = _media.Sign($"/api/docagent/receipts/{r.Id}/image", "receipt", r.Id, UserId);
        return Ok(rows);
    }

    /// <summary>One entry's photo: for the signed-in owner, or the holder of the signed <c>imageUrl</c>.</summary>
    [HttpGet("receipts/{id:int}/image")]
    [AllowAnonymous, MoneyManager.Api.Services.Security.SignedUrlAccess]
    public async Task<IActionResult> GetReceiptImage(int id, [FromQuery] long exp, [FromQuery] string? sig)
    {
        var row = (await _db.Database.SqlQuery<StoredImageRow>($@"
            SELECT ""UserId"", ""ImageData"" FROM ""Receipts"" WHERE ""Id""={id}").ToListAsync()).FirstOrDefault();
        return StoredImages.Serve(this, _media, "receipt", id, row, exp, sig);
    }

    [HttpPost("receipts")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> AddReceipt([FromBody] ReceiptSnapRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.ImageData))
            return BadRequest(new { message = "Add a photo of the receipt." });
        if (req.ImageData.Length > MaxImageChars)
            return BadRequest(new { message = "That photo is too large — please try again." });

        if (!_ai.SupportsVision)
            return StatusCode(503, new { message = "Receipt analysis is not available right now." });

        if (!AiChatText.TryDecodeDataUri(req.ImageData, out var bytes, out var mime))
            return BadRequest(new { message = "That image could not be read — try again." });

        string raw;
        try
        {
            var messages = new List<AiMessage>
            {
                AiMessage.System($@"You extract structured data from a photo of a single receipt or simple invoice.
Return ONLY JSON (no markdown fences):
{{
  ""merchant"": ""store/vendor name"",
  ""date"": ""purchase date as yyyy-MM-dd, or """" if not visible"",
  ""currency"": ""3-letter code if determinable (NZD, USD, EUR...), else the symbol shown"",
  ""total"": 0.00,
  ""tax"": 0.00,
  ""paymentMethod"": ""card | cash | other | """",
  ""category"": ""one of: {string.Join(" | ", ReceiptCategories)}"",
  ""items"": [{{ ""name"": ""item"", ""qty"": 1, ""price"": 0.00 }}]
}}
Rules: amounts are plain numbers (no symbols). Max 30 items; collapse duplicates. Never include card numbers.
If the photo is not a receipt or invoice, return {{""error"": ""not-receipt""}}."),
                AiMessage.User(new[]
                {
                    AiPart.FromText("Extract this receipt."),
                    AiPart.Image(bytes, mime)
                })
            };
            // Saved for the user, so leaving the page must not cancel it.
            var result = await _ai.CompleteChatAsync(messages, new AiChatOptions(MaxOutputTokens: 1500), CancellationToken.None);
            raw = result.Text;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Receipt extraction failed");
            return StatusCode(500, new { message = "Could not read the receipt — try a clearer photo." });
        }

        // Parse the model's JSON
        string merchant = "Receipt", date = "", currency = "", payment = "", category = "other", itemsJson = "[]";
        double total = 0, tax = 0;
        try
        {
            var json = raw.Trim();
            json = LlmJson.ExtractJsonBlock(json);
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.TryGetProperty("error", out var errEl) && errEl.GetString() == "not-receipt")
                return BadRequest(new { message = "That doesn't look like a receipt — try a clear photo of one receipt." });
            string Str(string p) => r.TryGetProperty(p, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() ?? "" : "";
            double Num(string p) => r.TryGetProperty(p, out var el) && el.ValueKind == JsonValueKind.Number ? el.GetDouble() : 0;
            merchant = string.IsNullOrWhiteSpace(Str("merchant")) ? "Receipt" : Str("merchant");
            date = Str("date");
            currency = Str("currency");
            payment = Str("paymentMethod");
            var cat = Str("category").ToLowerInvariant();
            category = ReceiptCategories.Contains(cat) ? cat : "other";
            total = Math.Round(Num("total"), 2);
            tax = Math.Round(Num("tax"), 2);
            if (r.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
                itemsJson = itemsEl.GetRawText();
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Receipt JSON parse failed — saving defaults"); }

        if (!Regex.IsMatch(date, @"^\d{4}-\d{2}-\d{2}$")) date = DateTime.UtcNow.ToString("yyyy-MM-dd");

        var now = DateTime.UtcNow.ToString("o");
        var row = (await _db.Database.SqlQuery<ReceiptRow>($@"
            INSERT INTO ""Receipts"" (""UserId"", ""Merchant"", ""PurchaseDate"", ""Currency"", ""Total"", ""Tax"", ""PaymentMethod"", ""Category"", ""ItemsJson"", ""ImageData"", ""CreatedAt"")
            VALUES ({UserId}, {merchant}, {date}, {currency}, {total}, {tax}, {payment}, {category}, {itemsJson}, {req.ImageData}, {now})
            RETURNING ""Id"", ""Merchant"", ""PurchaseDate"", ""Currency"", ""Total"", ""Tax"", ""PaymentMethod"", ""Category"", ""ItemsJson"", ""ImageData"", ""CreatedAt""").ToListAsync()).FirstOrDefault();

        var receiptContent =
            $"Merchant: {merchant}\nDate: {date}\nTotal: {currency} {total}\nTax: {tax}\nPayment: {payment}\nCategory: {category}\nItems: {itemsJson}";
        return Ok(row);
    }

    [HttpPut("receipts/{id:int}")]
    public async Task<IActionResult> UpdateReceipt(int id, [FromBody] ReceiptUpdateRequest req)
    {
        var category = !string.IsNullOrWhiteSpace(req.Category) && ReceiptCategories.Contains(req.Category.ToLowerInvariant())
            ? req.Category.ToLowerInvariant() : null;
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""Receipts"" SET
                ""Merchant"" = COALESCE({req.Merchant}, ""Merchant""),
                ""Category"" = COALESCE({category}, ""Category""),
                ""PurchaseDate"" = COALESCE({req.PurchaseDate}, ""PurchaseDate""),
                ""Total"" = COALESCE({req.Total}, ""Total"")
            WHERE ""Id""={id} AND ""UserId""={UserId}");
        return Ok(new { message = "Updated." });
    }

    [HttpDelete("receipts/{id:int}")]
    public async Task<IActionResult> DeleteReceipt(int id)
    {
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $@"DELETE FROM ""Receipts"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        return Ok(new { message = "Deleted." });
    }

    /// <summary>A list entry: <c>imageUrl</c> is a signed link to the photo, and ImageData is null unless asked for.</summary>
    public sealed class ReceiptListRow : ReceiptRow
    {
        [System.Text.Json.Serialization.JsonIgnore] public int HasImage { get; set; }
        [System.ComponentModel.DataAnnotations.Schema.NotMapped] public string? ImageUrl { get; set; }
    }

    public class ReceiptRow
    {
        public int Id { get; set; }
        public string? Merchant { get; set; }
        public string? PurchaseDate { get; set; }
        public string? Currency { get; set; }
        public double? Total { get; set; }
        public double? Tax { get; set; }
        public string? PaymentMethod { get; set; }
        public string? Category { get; set; }
        public string? ItemsJson { get; set; }
        public string? ImageData { get; set; }
        public string? CreatedAt { get; set; }
    }

    public class ReceiptSnapRequest { public string? ImageData { get; set; } }

    public class ReceiptUpdateRequest
    {
        public string? Merchant { get; set; }
        public string? Category { get; set; }
        public string? PurchaseDate { get; set; }
        public double? Total { get; set; }
    }

    // ── Streaming ─────────────────────────────────────────────────────────────

    private async Task StreamAnalysisAsync(
        string systemPrompt,
        List<AiPart> contentParts,
        Func<string, object, Task> send,
        StringBuilder sb,
        CancellationToken ct)
    {
        // Any configured provider; one that reads images when the documents include any.
        var messages = new List<AiMessage> { AiMessage.System(systemPrompt), AiMessage.User(contentParts) };
        await foreach (var text in _ai.StreamChatAsync(messages, new AiChatOptions(MaxOutputTokens: 8192), ct))
        {
            if (string.IsNullOrEmpty(text)) continue;
            sb.Append(text);
            await send("chunk", new { text });
        }
    }
}
