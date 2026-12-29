using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Subscriptions.Api.Data;
using Subscriptions.Api.Features;
using Subscriptions.Api.Services;

namespace Subscriptions.Api.Controllers;

/// <summary>
/// Subscriptions tracker: read a bank statement, find the recurring charges,
/// keep the ones the user confirms, and flag the ones worth a second look.
/// The statement is parsed in memory and discarded.
/// </summary>
[Authorize]
[ApiController]
[Route("api/subscriptions")]
public sealed class SubscriptionsController : ControllerBase
{
    private const long MaxUploadBytes = 10 * 1024 * 1024;
    private static readonly string[] Statuses = { "active", "paused", "cancelled" };

    private readonly SubscriptionStore _store;
    private readonly AppDbContext _db;
    private readonly AiText _ai;
    private readonly ILogger<SubscriptionsController> _logger;

    public SubscriptionsController(SubscriptionStore store, AppDbContext db, AiText ai, ILogger<SubscriptionsController> logger)
    { _store = store; _db = db; _ai = ai; _logger = logger; }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private static DateTime Today => DateTime.UtcNow.Date;

    // ── Read ────────────────────────────────────────────────────────────────

    public sealed record ChargeDto(string Date, decimal Amount);

    public sealed record SubscriptionDto(
        int Id, string Name, string Category, string Cadence, decimal Amount, string Currency, string Status,
        decimal MonthlyCost, decimal YearlyCost, string? FirstSeen, string? LastSeen, string? NextExpected,
        bool AmountVaries, string? ReviewedAt, string? RemindAfter, string? ReviewDecision, string? Notes,
        IReadOnlyList<string> Flags, int ChargeCount, IReadOnlyList<ChargeDto>? Charges);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var (items, _) = await BuildAsync(includeCharges: false, ct);
        var totals = items.Where(i => i.Status == "active").GroupBy(i => i.Currency).OrderBy(g => g.Key).Select(g => new
        {
            currency = g.Key,
            count = g.Count(),
            monthly = g.Sum(i => i.MonthlyCost),
            yearly = g.Sum(i => i.YearlyCost),
            byCategory = g.GroupBy(i => i.Category).Select(c => new { category = c.Key, count = c.Count(), monthly = c.Sum(i => i.MonthlyCost), yearly = c.Sum(i => i.YearlyCost) })
                .OrderByDescending(c => c.monthly).ToList(),
        }).ToList();
        return Ok(new { items, totals, categories = MerchantNormalizer.Categories, cadences = SubscriptionMath.CadenceNames, aiAvailable = _ai.IsAvailable });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken ct)
    {
        if (await _store.GetAsync(UserId, id, ct) == null) return NotFound(new { message = "Subscription not found." });
        var (items, _) = await BuildAsync(includeCharges: true, ct);
        return Ok(items.First(i => i.Id == id));
    }

    private async Task<(List<SubscriptionDto>, List<SubscriptionStore.SubRow>)> BuildAsync(bool includeCharges, CancellationToken ct)
    {
        var rows = await _store.ListAsync(UserId, ct);
        var charges = (await _store.ChargesAsync(UserId, null, ct)).ToLookup(c => c.SubscriptionId);
        List<Charge> History(int id) => charges[id]
            .Select(c => (Date: SubscriptionStore.ParseDay(c.ChargeDate), c.Amount)).Where(c => c.Date != null)
            .Select(c => new Charge(c.Date!.Value, Math.Round((decimal)c.Amount, 2))).OrderBy(c => c.Date).ToList();

        var inputs = rows.Select(r => new SubscriptionMath.FlagInput(r.Id, r.Status, r.Category ?? "other",
            SubscriptionStore.ParseDay(r.NextExpected), ParseInstant(r.ReviewedAt), SubscriptionStore.ParseDay(r.RemindAfter), History(r.Id))).ToList();

        var items = rows.Zip(inputs).Select(p =>
        {
            var (r, f) = p;
            var amount = Math.Round((decimal)(r.Amount ?? 0), 2);
            return new SubscriptionDto(r.Id, r.Name, r.Category ?? "other", r.Cadence, amount, r.Currency ?? "USD", r.Status,
                SubscriptionMath.Monthly(amount, r.Cadence), SubscriptionMath.Yearly(amount, r.Cadence), r.FirstSeen, r.LastSeen,
                r.Status == "active" ? r.NextExpected : null, r.AmountVaries == 1, r.ReviewedAt, r.RemindAfter, r.ReviewDecision, r.Notes,
                SubscriptionMath.Flags(f, inputs, Today), f.Charges.Count,
                includeCharges ? f.Charges.Select(c => new ChargeDto(SubscriptionStore.Day(c.Date), c.Amount)).ToList() : null);
        }).ToList();
        return (items, rows);
    }

    private static DateTime? ParseInstant(string? s) =>
        SubscriptionStore.ParseDay(s) ?? (DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var d) ? d : null);

    // ── Write ───────────────────────────────────────────────────────────────

    public sealed class SubscriptionInput
    {
        public string? Name { get; set; }
        public string? Category { get; set; }
        public string? Cadence { get; set; }
        public decimal? Amount { get; set; }
        public string? Currency { get; set; }
        public string? Status { get; set; }
        public string? NextExpected { get; set; }
        public string? Notes { get; set; }
    }

    private string? Validate(SubscriptionInput i, bool creating)
    {
        if (creating && string.IsNullOrWhiteSpace(i.Name)) return "Give the subscription a name.";
        if (i.Name != null && (i.Name.Trim().Length == 0 || i.Name.Length > 120)) return "The name must be 1 to 120 characters.";
        if (i.Category != null && !MerchantNormalizer.Categories.Contains(i.Category)) return "Unknown category.";
        if (creating && i.Cadence == null) return "Choose how often it's charged.";
        if (i.Cadence != null && !SubscriptionMath.CadenceNames.Contains(i.Cadence)) return "Unknown cadence.";
        if (creating && i.Amount == null) return "Enter the amount.";
        if (i.Amount is < 0 or > 1_000_000) return "The amount must be between 0 and 1,000,000.";
        if (i.Currency != null && StatementParser.NormaliseCurrency(i.Currency) == null) return "Use a three-letter currency code, like NZD.";
        if (i.Status != null && !Statuses.Contains(i.Status)) return "Status must be active, paused or cancelled.";
        if (!string.IsNullOrEmpty(i.NextExpected) && SubscriptionStore.ParseDay(i.NextExpected) == null) return "The next charge date must be yyyy-MM-dd.";
        if (i.Notes is { Length: > 1000 }) return "Notes are limited to 1,000 characters.";
        return null;
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SubscriptionInput input, CancellationToken ct)
    {
        if (Validate(input, true) is string error) return BadRequest(new { message = error });
        var name = input.Name!.Trim();
        var id = await _store.CreateAsync(UserId, name, MerchantNormalizer.Key(name), input.Category ?? MerchantNormalizer.GuessCategory(MerchantNormalizer.Key(name)),
            input.Cadence!, Math.Round(input.Amount!.Value, 2), StatementParser.NormaliseCurrency(input.Currency) ?? "USD",
            string.IsNullOrEmpty(input.NextExpected) ? null : input.NextExpected, input.Notes, ct);
        await UpcomingWriter.SyncAsync(_db, id, ct);
        return await Get(id, ct);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] SubscriptionInput input, CancellationToken ct)
    {
        if (Validate(input, false) is string error) return BadRequest(new { message = error });
        var existing = await _store.GetAsync(UserId, id, ct);
        if (existing == null) return NotFound(new { message = "Subscription not found." });

        var status = input.Status ?? existing.Status;
        string? next = input.NextExpected switch { null => existing.NextExpected, "" => null, var v => v };
        if (status != "active") next = null;
        var name = input.Name?.Trim();
        var amount = input.Amount is decimal a ? (double?)(double)Math.Round(a, 2) : null;
        var currency = input.Currency != null ? StatementParser.NormaliseCurrency(input.Currency) : null;
        var now = DateTime.UtcNow.ToString("o");
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""Subscriptions"" SET
                ""Name"" = COALESCE({name}, ""Name""), ""Category"" = COALESCE({input.Category}, ""Category""),
                ""Cadence"" = COALESCE({input.Cadence}, ""Cadence""), ""Amount"" = COALESCE({amount}, ""Amount""),
                ""Currency"" = COALESCE({currency}, ""Currency""), ""Status"" = {status}, ""NextExpected"" = {next},
                ""Notes"" = COALESCE({input.Notes}, ""Notes""), ""UpdatedAt"" = {now}
            WHERE ""Id"" = {id} AND ""UserId"" = {UserId}", ct);
        // Reactivating, or a new cadence, re-derives the next charge from the history.
        if (status == "active" && (existing.Status != "active" || input.Cadence != null) && input.NextExpected == null)
            await _store.RefreshAsync(UserId, id, ct);
        await UpcomingWriter.SyncAsync(_db, id, ct);
        return await Get(id, ct);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct) =>
        await _store.DeleteAsync(UserId, id, ct) ? Ok(new { message = "Removed." }) : NotFound(new { message = "Subscription not found." });

    public sealed class ReviewInput { public string? Decision { get; set; } }

    /// <summary>"Still using it?": keep, cancel (history kept, no more expected charges), or ask again in 30 days.</summary>
    [HttpPost("{id:int}/review")]
    public async Task<IActionResult> Review(int id, [FromBody] ReviewInput input, CancellationToken ct)
    {
        if (input.Decision is not ("keep" or "cancel" or "later")) return BadRequest(new { message = "Decision must be keep, cancel or later." });
        if (await _store.GetAsync(UserId, id, ct) == null) return NotFound(new { message = "Subscription not found." });
        var today = SubscriptionStore.Day(Today);
        var now = DateTime.UtcNow.ToString("o");
        switch (input.Decision)
        {
            case "keep":
                await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""Subscriptions"" SET ""ReviewedAt""={today}, ""ReviewDecision""={"keep"}, ""RemindAfter""={(string?)null}, ""UpdatedAt""={now} WHERE ""Id""={id} AND ""UserId""={UserId}", ct);
                break;
            case "cancel":
                await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""Subscriptions"" SET ""ReviewedAt""={today}, ""ReviewDecision""={"cancel"}, ""Status""={"cancelled"}, ""NextExpected""={(string?)null}, ""RemindAfter""={(string?)null}, ""UpdatedAt""={now} WHERE ""Id""={id} AND ""UserId""={UserId}", ct);
                break;
            default:
                var later = SubscriptionStore.Day(Today.AddDays(30));
                await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""Subscriptions"" SET ""ReviewDecision""={"later"}, ""RemindAfter""={later}, ""UpdatedAt""={now} WHERE ""Id""={id} AND ""UserId""={UserId}", ct);
                break;
        }
        await UpcomingWriter.SyncAsync(_db, id, ct);
        return await Get(id, ct);
    }

    // ── Statement upload ────────────────────────────────────────────────────

    /// <summary>
    /// Parse a statement and return the recurring charges found in it. Nothing
    /// is saved: the user picks what to keep and posts it to <c>import</c>.
    /// When the columns or the date order can't be told apart, <c>needsMapping</c>
    /// is set and the file is posted again with <c>mapping</c>.
    /// </summary>
    [HttpPost("statement")]
    [RequestSizeLimit(MaxUploadBytes + 64 * 1024)]
    public async Task<IActionResult> Statement([FromForm] IFormFile? file, [FromForm] string? mapping, [FromForm] string? currency, CancellationToken ct)
    {
        if (file == null || file.Length == 0) return BadRequest(new { message = "Choose a statement file." });
        if (file.Length > MaxUploadBytes) return BadRequest(new { message = "That file is over 10 MB." });
        ColumnMapping? given = null;
        if (!string.IsNullOrWhiteSpace(mapping))
        {
            try { given = JsonSerializer.Deserialize<ColumnMapping>(mapping, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
            catch (JsonException) { return BadRequest(new { message = "The column mapping could not be read." }); }
        }

        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            await file.CopyToAsync(ms, ct);
            bytes = ms.ToArray();
        }

        StatementAnalysis analysis;
        try
        {
            analysis = StatementParser.Analyze(StatementParser.ReadRecords(bytes, file.FileName), given, currency);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogInformation(ex, "Statement could not be read");
            return BadRequest(new { message = ex is UserFacingException ? ex.Message : "That file could not be read as a statement. Try a CSV export from your bank." });
        }

        var existing = await _store.ListAsync(UserId, ct);
        var candidates = analysis.NeedsMapping && given == null ? new List<RecurringCandidate>() : RecurringDetector.Detect(analysis.Transactions);
        var spending = analysis.Transactions.Where(t => t.IsSpending).ToList();
        return Ok(new
        {
            headers = analysis.Headers,
            preview = analysis.Preview,
            mapping = analysis.Mapping,
            needsMapping = analysis.NeedsMapping,
            issues = analysis.Issues,
            transactionCount = analysis.Transactions.Count,
            skippedRows = analysis.SkippedRows,
            from = spending.Count == 0 ? null : SubscriptionStore.Day(spending.Min(t => t.Date)),
            to = spending.Count == 0 ? null : SubscriptionStore.Day(spending.Max(t => t.Date)),
            candidates = candidates.Select(c =>
            {
                var match = existing.Where(e => e.MerchantKey == c.MerchantKey && (e.Currency ?? "") == c.Currency).Select(e => e.Id).Cast<int?>().FirstOrDefault();
                return new
                {
                    merchantKey = c.MerchantKey, name = c.Name, category = c.Category, currency = c.Currency, cadence = c.Cadence,
                    amount = c.Amount, amountVaries = c.AmountVaries, nextExpected = SubscriptionStore.Day(c.NextExpected),
                    monthlyCost = SubscriptionMath.Monthly(c.Amount, c.Cadence),
                    charges = c.Charges.Select(x => new ChargeDto(SubscriptionStore.Day(x.Date), x.Amount)),
                    existingId = match,
                };
            }),
        });
    }

    public sealed class ImportItem
    {
        public int? ExistingId { get; set; }
        public string? MerchantKey { get; set; }
        public string? Name { get; set; }
        public string? Category { get; set; }
        public string? Cadence { get; set; }
        public string? Currency { get; set; }
        public List<ChargeDto>? Charges { get; set; }
    }

    public sealed class ImportInput { public List<ImportItem>? Items { get; set; } }

    /// <summary>
    /// Keep the chosen candidates. A candidate that matches a saved
    /// subscription (same merchant and currency) adds only the charges not
    /// already recorded, so uploading overlapping statements never duplicates.
    /// </summary>
    [HttpPost("import")]
    public async Task<IActionResult> Import([FromBody] ImportInput input, CancellationToken ct)
    {
        var items = input.Items ?? new();
        if (items.Count == 0) return BadRequest(new { message = "Choose at least one subscription to keep." });
        if (items.Count > 200) return BadRequest(new { message = "Keep up to 200 at a time." });
        foreach (var i in items)
        {
            if (string.IsNullOrWhiteSpace(i.Name) || i.Name.Length > 120) return BadRequest(new { message = "Every subscription needs a name of up to 120 characters." });
            if (i.Cadence == null || !SubscriptionMath.CadenceNames.Contains(i.Cadence)) return BadRequest(new { message = "Unknown cadence." });
            if (i.Category != null && !MerchantNormalizer.Categories.Contains(i.Category)) return BadRequest(new { message = "Unknown category." });
            if (StatementParser.NormaliseCurrency(i.Currency) == null) return BadRequest(new { message = "Every subscription needs a currency." });
            if (i.Charges == null || i.Charges.Count == 0 || i.Charges.Count > 500) return BadRequest(new { message = "Every subscription needs its charges." });
            if (i.Charges.Any(c => SubscriptionStore.ParseDay(c.Date) == null || c.Amount <= 0 || c.Amount > 1_000_000)) return BadRequest(new { message = "A charge has an invalid date or amount." });
            if (i.MerchantKey is { Length: > 80 }) return BadRequest(new { message = "Merchant key too long." });
        }

        var existing = await _store.ListAsync(UserId, ct);
        int created = 0, merged = 0, chargesAdded = 0;
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        foreach (var i in items)
        {
            var currency = StatementParser.NormaliseCurrency(i.Currency)!;
            var key = string.IsNullOrWhiteSpace(i.MerchantKey) ? MerchantNormalizer.Key(i.Name) : i.MerchantKey.Trim();
            var target = (i.ExistingId is int eid ? existing.FirstOrDefault(e => e.Id == eid) : null)
                ?? existing.FirstOrDefault(e => e.MerchantKey == key && (e.Currency ?? "") == currency);
            var charges = i.Charges!.Select(c => new Charge(SubscriptionStore.ParseDay(c.Date)!.Value, Math.Round(c.Amount, 2))).ToList();
            int id;
            if (target == null)
            {
                id = await _store.CreateAsync(UserId, i.Name!.Trim(), key, i.Category ?? MerchantNormalizer.GuessCategory(key), i.Cadence!,
                    charges.OrderBy(c => c.Date).Last().Amount, currency, null, null, ct);
                existing.Add(new SubscriptionStore.SubRow { Id = id, MerchantKey = key, Currency = currency });
                created++;
            }
            else { id = target.Id; merged++; }
            chargesAdded += await _store.MergeChargesAsync(UserId, id, charges, currency, ct);
            await UpcomingWriter.SyncAsync(_db, id, ct);
        }
        await tx.CommitAsync(ct);
        return Ok(new { created, merged, chargesAdded });
    }

    // ── Optional AI ─────────────────────────────────────────────────────────

    public sealed class TidyInput { public List<string>? Names { get; set; } }

    /// <summary>
    /// Optional: tidy merchant names ("AMZN MKTP" → "Amazon Marketplace").
    /// Names only; whether something is recurring is never the model's call.
    /// </summary>
    [HttpPost("tidy-names")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> TidyNames([FromBody] TidyInput input, CancellationToken ct)
    {
        var names = (input.Names ?? new()).Select(n => (n ?? "").Trim()).ToList();
        if (names.Count == 0 || names.Count > 100 || names.Any(n => n.Length == 0 || n.Length > 120))
            return BadRequest(new { message = "Send 1 to 100 names of up to 120 characters." });
        try
        {
            var text = await _ai.CompleteAsync(UserId, "subscriptions.tidy-names",
                "You tidy merchant names from bank statements into the brand or service name a person would recognise (\"AMZN MKTP\" -> \"Amazon Marketplace\", \"Spotify Stockholm\" -> \"Spotify\"). Keep the order and the count. Return ONLY JSON: {\"names\":[\"...\"]}",
                JsonSerializer.Serialize(new { names }), 1500, ct);
            var tidy = LlmJson.Parse<TidyInput>(text)?.Names;
            if (tidy == null || tidy.Count != names.Count) return Ok(new { names });
            return Ok(new { names = tidy.Select((t, i) => string.IsNullOrWhiteSpace(t) || t.Length > 120 ? names[i] : t.Trim()).ToList() });
        }
        catch (AiUnavailableException ex)
        {
            return StatusCode(503, new { message = ex.Message });
        }
        catch (UserFacingException ex)
        {
            return StatusCode(502, new { message = ex.Message });
        }
    }
}
