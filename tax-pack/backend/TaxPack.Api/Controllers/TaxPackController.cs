using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using TaxPack.Api.Data;
using TaxPack.Api.Features;
using TaxPack.Api.Services;

namespace TaxPack.Api.Controllers;

/// <summary>
/// Tax pack: a year's receipts, bills and subscription charges as categorised
/// totals for an accountant. Reads Money Manager's and Subscriptions' databases
/// read-only (<see cref="TaxPackSources"/>); stores only the user's tax-year
/// start, category set, per-item recategorisations and items entered here.
/// </summary>
[Authorize]
[ApiController]
[Route("api/tax-pack")]
public sealed class TaxPackController : ControllerBase
{
    public const string Disclaimer = "This is a summary of your records, not tax advice.";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AppDbContext _db;
    private readonly AiText _ai;
    private readonly PdfRenderer _pdf;
    private readonly TaxPackSources _sources;
    private readonly ILogger<TaxPackController> _logger;

    public TaxPackController(AppDbContext db, AiText ai, PdfRenderer pdf, TaxPackSources sources, ILogger<TaxPackController> logger)
    { _db = db; _ai = ai; _pdf = pdf; _sources = sources; _logger = logger; }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    // ── Settings ────────────────────────────────────────────────────────────

    private sealed class SettingsRow
    {
        public string? Preset { get; set; }
        public int StartMonth { get; set; }
        public int StartDay { get; set; }
        public string? CategoriesJson { get; set; }
        public string? MappingJson { get; set; }
    }

    public sealed record Settings(string Preset, int StartMonth, int StartDay, List<TaxCategory> Categories, Dictionary<string, string> Mapping);

    private async Task<Settings> LoadSettingsAsync(CancellationToken ct)
    {
        var row = (await _db.Database.SqlQuery<SettingsRow>($@"
            SELECT ""Preset"", ""StartMonth"", ""StartDay"", ""CategoriesJson"", ""MappingJson"" FROM ""TaxPackSettings"" WHERE ""UserId""={UserId}").ToListAsync(ct)).FirstOrDefault();
        var preset = TaxYear.Default;
        var categories = Parse<List<TaxCategory>>(row?.CategoriesJson) is { Count: > 0 } c ? c : TaxPackBuilder.DefaultCategories.ToList();
        if (!categories.Any(x => x.Name == TaxPackBuilder.Other)) categories.Add(new TaxCategory(TaxPackBuilder.Other, false));
        var mapping = new Dictionary<string, string>(TaxPackBuilder.DefaultMapping);
        foreach (var (k, v) in Parse<Dictionary<string, string>>(row?.MappingJson) ?? new()) mapping[k] = v;
        return row == null || !TaxYear.IsValidStart(row.StartMonth, row.StartDay)
            ? new Settings(preset.Key, preset.Month, preset.Day, categories, mapping)
            : new Settings(row.Preset ?? "custom", row.StartMonth, row.StartDay, categories, mapping);
    }

    private static T? Parse<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<T>(json, Json); } catch (JsonException) { return null; }
    }

    private async Task SaveSettingsAsync(Settings s, CancellationToken ct)
    {
        var now = DateTime.UtcNow.ToString("o");
        var cats = JsonSerializer.Serialize(s.Categories, Json);
        // Only the user's departures from the default mapping are stored.
        var mapping = JsonSerializer.Serialize(s.Mapping.Where(kv => !TaxPackBuilder.DefaultMapping.TryGetValue(kv.Key, out var d) || d != kv.Value)
            .ToDictionary(kv => kv.Key, kv => kv.Value), Json);
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""TaxPackSettings"" SET ""Preset""={s.Preset}, ""StartMonth""={s.StartMonth}, ""StartDay""={s.StartDay}, ""CategoriesJson""={cats}, ""MappingJson""={mapping}, ""UpdatedAt""={now}
            WHERE ""UserId""={UserId}", ct);
        if (n == 0)
            await _db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO ""TaxPackSettings"" (""UserId"", ""Preset"", ""StartMonth"", ""StartDay"", ""CategoriesJson"", ""MappingJson"", ""UpdatedAt"")
                VALUES ({UserId}, {s.Preset}, {s.StartMonth}, {s.StartDay}, {cats}, {mapping}, {now})", ct);
    }

    private object SettingsView(Settings s)
    {
        var today = DateTime.UtcNow.Date;
        var aiAvailable = _ai.IsAvailable;
        var current = TaxYear.StartYearOf(today, s.StartMonth, s.StartDay);
        return new
        {
            preset = s.Preset,
            startMonth = s.StartMonth,
            startDay = s.StartDay,
            presets = TaxYear.Presets,
            categories = s.Categories,
            mapping = s.Mapping.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv =>
            {
                var i = kv.Key.IndexOf(':');
                return new { source = kv.Key[..i], sourceCategory = kv.Key[(i + 1)..], category = kv.Value };
            }),
            currentStartYear = current,
            years = Enumerable.Range(0, 7).Select(i => TaxYear.For(current - i, s.StartMonth, s.StartDay))
                .Select(y => new { y.StartYear, y.Label, start = y.Start.ToString("yyyy-MM-dd"), end = y.End.ToString("yyyy-MM-dd") }),
            disclaimer = Disclaimer,
            aiAvailable,
        };
    }

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings(CancellationToken ct) => Ok(SettingsView(await LoadSettingsAsync(ct)));

    public sealed class MappingInput { public string? Source { get; set; } public string? SourceCategory { get; set; } public string? Category { get; set; } }

    public sealed class SettingsInput
    {
        public string? Preset { get; set; }
        public int? StartMonth { get; set; }
        public int? StartDay { get; set; }
        public List<TaxCategory>? Categories { get; set; }
        public List<MappingInput>? Mapping { get; set; }
        /// <summary>Old name → new name, so mappings and recategorised items follow a renamed category.</summary>
        public Dictionary<string, string>? Renames { get; set; }
    }

    [HttpPut("settings")]
    public async Task<IActionResult> PutSettings([FromBody] SettingsInput input, CancellationToken ct)
    {
        var s = await LoadSettingsAsync(ct);
        string preset = s.Preset; int month = s.StartMonth, day = s.StartDay;
        if (input.Preset != null)
        {
            if (input.Preset == "custom")
            {
                if (input.StartMonth is not int m || input.StartDay is not int d || !TaxYear.IsValidStart(m, d))
                    return BadRequest(new { message = "Pick a start month and day that exist every year (not 29 February)." });
                (preset, month, day) = ("custom", m, d);
            }
            else if (TaxYear.Presets.FirstOrDefault(p => p.Key == input.Preset) is TaxYearPreset p) (preset, month, day) = (p.Key, p.Month, p.Day);
            else return BadRequest(new { message = "Unknown tax year preset." });
        }

        var categories = s.Categories;
        if (input.Categories != null)
        {
            var names = input.Categories.Select(c => (c.Name ?? "").Trim()).ToList();
            if (names.Count is 0 or > 40 || names.Any(n => n.Length is 0 or > 60) || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count)
                return BadRequest(new { message = "Use 1 to 40 categories with different names of up to 60 characters." });
            categories = input.Categories.Select(c => new TaxCategory(c.Name.Trim(), c.Deductible)).ToList();
            if (!categories.Any(c => c.Name == TaxPackBuilder.Other)) categories.Add(new TaxCategory(TaxPackBuilder.Other, false));
        }

        var mapping = s.Mapping;
        foreach (var (from, to) in input.Renames ?? new())
        {
            if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to) || to.Length > 60) continue;
            foreach (var k in mapping.Where(kv => kv.Value == from).Select(kv => kv.Key).ToList()) mapping[k] = to.Trim();
            await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""TaxPackOverrides"" SET ""Category""={to.Trim()} WHERE ""UserId""={UserId} AND ""Category""={from}", ct);
        }
        foreach (var m in input.Mapping ?? new())
        {
            if (m.Source == null || m.Source == "manual" || !TaxPackBuilder.Sources.Contains(m.Source) || string.IsNullOrWhiteSpace(m.SourceCategory) || m.SourceCategory.Length > 60)
                return BadRequest(new { message = "Unknown source in the category mapping." });
            if (m.Category == null || !categories.Any(c => c.Name == m.Category))
                return BadRequest(new { message = $"Map to one of your categories." });
            mapping[TaxPackBuilder.MappingKey(m.Source, m.SourceCategory)] = m.Category;
        }

        var saved = new Settings(preset, month, day, categories, mapping);
        await SaveSettingsAsync(saved, ct);
        return Ok(SettingsView(saved));
    }

    // ── The pack ────────────────────────────────────────────────────────────

    private sealed class OverrideRow { public string SourceType { get; set; } = ""; public int SourceId { get; set; } public string Category { get; set; } = ""; }

    private async Task<(Pack Pack, List<SourceStatus> Statuses)?> BuildAsync(int startYear, CancellationToken ct)
    {
        if (startYear is < 1990 or > 2100) return null;
        var s = await LoadSettingsAsync(ct);
        var overrides = (await _db.Database.SqlQuery<OverrideRow>($@"SELECT ""SourceType"", ""SourceId"", ""Category"" FROM ""TaxPackOverrides"" WHERE ""UserId""={UserId}").ToListAsync(ct))
            .GroupBy(o => (o.SourceType, o.SourceId)).ToDictionary(g => g.Key, g => g.Last().Category);
        var gathered = await _sources.GatherAsync(UserId, ct);
        return (TaxPackBuilder.Build(TaxYear.For(startYear, s.StartMonth, s.StartDay), gathered.Items, s.Categories, s.Mapping, overrides), gathered.Statuses);
    }

    private static object View(Pack p, List<SourceStatus> statuses) => new
    {
        sourceStatus = statuses,
        year = new { p.Year.StartYear, p.Year.Label, start = p.Year.Start.ToString("yyyy-MM-dd"), end = p.Year.End.ToString("yyyy-MM-dd") },
        sources = p.Sources,
        duplicatesSkipped = p.DuplicatesSkipped,
        items = p.Items,
        totals = p.Totals,
        disclaimer = Disclaimer,
    };

    [HttpGet("years/{startYear:int}")]
    public async Task<IActionResult> GetYear(int startYear, CancellationToken ct) =>
        await BuildAsync(startYear, ct) is var (p, st) ? Ok(View(p, st)) : BadRequest(new { message = "Pick a year between 1990 and 2100." });

    public sealed class RecategoriseInput { public string? Category { get; set; } }

    /// <summary>Put one item in a different category, or back to its mapped one (category null).</summary>
    [HttpPut("items/{source}/{id:int}")]
    public async Task<IActionResult> Recategorise(string source, int id, [FromBody] RecategoriseInput input, CancellationToken ct)
    {
        if (!TaxPackBuilder.Sources.Contains(source)) return NotFound(new { message = "Item not found." });
        // Only an item this user can see (their own entry, or, for Atrium's local owner, a record in another app) can be filed.
        var gathered = await _sources.GatherAsync(UserId, ct);
        if (!gathered.Items.Any(i => i.Source == source && i.SourceId == id)) return NotFound(new { message = "Item not found." });

        var s = await LoadSettingsAsync(ct);
        if (input.Category != null && !s.Categories.Any(c => c.Name == input.Category)) return BadRequest(new { message = "Pick one of your categories." });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""TaxPackOverrides"" WHERE ""UserId""={UserId} AND ""SourceType""={source} AND ""SourceId""={id}", ct);
        if (input.Category != null)
            await _db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO ""TaxPackOverrides"" (""UserId"", ""SourceType"", ""SourceId"", ""Category"", ""UpdatedAt"")
                VALUES ({UserId}, {source}, {id}, {input.Category}, {DateTime.UtcNow.ToString("o")})", ct);
        return Ok(new { source, id, category = input.Category });
    }

    // ── Items entered here ──────────────────────────────────────────────────

    public sealed class ManualInput
    {
        public string? Date { get; set; }
        public string? Merchant { get; set; }
        public decimal? Amount { get; set; }
        public string? Currency { get; set; }
        public string? Category { get; set; }
        public string? Notes { get; set; }
    }

    private sealed class ManualRow
    {
        public int Id { get; set; }
        public string Date { get; set; } = "";
        public string Merchant { get; set; } = "";
        public double Amount { get; set; }
        public string? Currency { get; set; }
        public string? Category { get; set; }
        public string? Notes { get; set; }
    }

    private static object ManualView(ManualRow r) => new { r.Id, r.Date, r.Merchant, amount = Math.Round((decimal)r.Amount, 2), currency = r.Currency ?? "", category = r.Category ?? TaxPackBuilder.Other, r.Notes };

    private async Task<ManualRow?> ManualAsync(int id, CancellationToken ct) =>
        (await _db.Database.SqlQuery<ManualRow>($@"SELECT ""Id"", ""Date"", ""Merchant"", ""Amount"", ""Currency"", ""Category"", ""Notes"" FROM ""TaxPackManualItems"" WHERE ""Id""={id} AND ""UserId""={UserId}").ToListAsync(ct)).FirstOrDefault();

    private async Task<string?> ValidateManualAsync(ManualInput i, bool creating, CancellationToken ct)
    {
        if (creating && (i.Date == null || i.Merchant == null || i.Amount == null)) return "Enter the date, who you paid and the amount.";
        if (i.Date != null && TaxPackSources.Day(i.Date) is not DateTime d) return "The date must be yyyy-MM-dd.";
        if (i.Merchant != null && (i.Merchant.Trim().Length is 0 or > 120)) return "Who you paid must be 1 to 120 characters.";
        if (i.Amount is <= 0 or > 10_000_000) return "The amount must be more than 0 and at most 10,000,000.";
        if (i.Currency != null && i.Currency.Trim().Length > 0 && !Currency.IsCode(Currency.Normalise(i.Currency))) return "Use a three-letter currency code, like NZD.";
        if (i.Notes is { Length: > 500 }) return "Notes are limited to 500 characters.";
        if (i.Category != null && !(await LoadSettingsAsync(ct)).Categories.Any(c => c.Name == i.Category)) return "Pick one of your categories.";
        return null;
    }

    [HttpGet("manual")]
    public async Task<IActionResult> ListManual(CancellationToken ct) =>
        Ok((await _db.Database.SqlQuery<ManualRow>($@"SELECT ""Id"", ""Date"", ""Merchant"", ""Amount"", ""Currency"", ""Category"", ""Notes"" FROM ""TaxPackManualItems"" WHERE ""UserId""={UserId} ORDER BY ""Date"" DESC, ""Id"" DESC").ToListAsync(ct)).Select(ManualView));

    [HttpGet("manual/{id:int}")]
    public async Task<IActionResult> GetManual(int id, CancellationToken ct) =>
        await ManualAsync(id, ct) is ManualRow r ? Ok(ManualView(r)) : NotFound(new { message = "Item not found." });

    [HttpPost("manual")]
    public async Task<IActionResult> CreateManual([FromBody] ManualInput input, CancellationToken ct)
    {
        if (await ValidateManualAsync(input, true, ct) is string error) return BadRequest(new { message = error });
        var now = DateTime.UtcNow.ToString("o");
        var day = TaxPackSources.Day(input.Date)!.Value.ToString("yyyy-MM-dd");
        var ids = await _db.Database.SqlQuery<int>($@"
            INSERT INTO ""TaxPackManualItems"" (""UserId"", ""Date"", ""Merchant"", ""Amount"", ""Currency"", ""Category"", ""Notes"", ""CreatedAt"", ""UpdatedAt"")
            VALUES ({UserId}, {day}, {input.Merchant!.Trim()}, {(double)Math.Round(input.Amount!.Value, 2)}, {Currency.Normalise(input.Currency)}, {input.Category ?? TaxPackBuilder.Other}, {input.Notes}, {now}, {now})
            RETURNING ""Id"" AS ""Value""").ToListAsync(ct);
        return await GetManual(ids.First(), ct);
    }

    [HttpPut("manual/{id:int}")]
    public async Task<IActionResult> UpdateManual(int id, [FromBody] ManualInput input, CancellationToken ct)
    {
        if (await ManualAsync(id, ct) == null) return NotFound(new { message = "Item not found." });
        if (await ValidateManualAsync(input, false, ct) is string error) return BadRequest(new { message = error });
        var day = input.Date == null ? null : TaxPackSources.Day(input.Date)!.Value.ToString("yyyy-MM-dd");
        double? amount = input.Amount is decimal a ? (double)Math.Round(a, 2) : null;
        var currency = input.Currency == null ? null : Currency.Normalise(input.Currency);
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""TaxPackManualItems"" SET ""Date""=COALESCE({day}, ""Date""), ""Merchant""=COALESCE({input.Merchant?.Trim()}, ""Merchant""),
                ""Amount""=COALESCE({amount}, ""Amount""), ""Currency""=COALESCE({currency}, ""Currency""), ""Category""=COALESCE({input.Category}, ""Category""),
                ""Notes""=COALESCE({input.Notes}, ""Notes""), ""UpdatedAt""={DateTime.UtcNow.ToString("o")}
            WHERE ""Id""={id} AND ""UserId""={UserId}", ct);
        return await GetManual(id, ct);
    }

    [HttpDelete("manual/{id:int}")]
    public async Task<IActionResult> DeleteManual(int id, CancellationToken ct)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""TaxPackManualItems"" WHERE ""Id""={id} AND ""UserId""={UserId}", ct);
        if (n == 0) return NotFound(new { message = "Item not found." });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""TaxPackOverrides"" WHERE ""UserId""={UserId} AND ""SourceType""={"manual"} AND ""SourceId""={id}", ct);
        return Ok(new { message = "Removed." });
    }

    // ── Exports ─────────────────────────────────────────────────────────────

    private static string Cell(string? v)
    {
        var s = v ?? "";
        if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }

    [HttpGet("years/{startYear:int}/csv")]
    public async Task<IActionResult> Csv(int startYear, CancellationToken ct)
    {
        if (await BuildAsync(startYear, ct) is not var (p, _)) return BadRequest(new { message = "Pick a year between 1990 and 2100." });
        var sb = new StringBuilder();
        sb.AppendLine("date,merchant,amount,currency,category,deductible,source,source_category");
        foreach (var i in p.Items)
            sb.AppendJoin(',', i.Date, Cell(i.Merchant), i.Amount.ToString("0.00", CultureInfo.InvariantCulture), Cell(i.Currency), Cell(i.Category),
                i.Deductible ? "yes" : "no", i.Source, Cell(i.SourceCategory)).AppendLine();
        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"tax-pack-{p.Year.Label}.csv");
    }

    [HttpGet("years/{startYear:int}/pdf")]
    public async Task<IActionResult> Pdf(int startYear, CancellationToken ct)
    {
        if (await BuildAsync(startYear, ct) is not var (p, st)) return BadRequest(new { message = "Pick a year between 1990 and 2100." });
        try
        {
            var pdf = await _pdf.RenderAsync(SummaryHtml(p, st), ct);
            return File(pdf, "application/pdf", $"tax-pack-{p.Year.Label}.pdf");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Tax pack PDF failed");
            return StatusCode(503, new { message = ex is UserFacingException ? ex.Message : "The PDF could not be made on this computer. Use Print instead, or download the CSV." });
        }
    }

    private static string SourceName(string source, int n) => source switch
    {
        "receipt" => n == 1 ? "receipt" : "receipts",
        "bill" => n == 1 ? "bill" : "bills",
        "subscription" => n == 1 ? "subscription charge" : "subscription charges",
        _ => n == 1 ? "item entered here" : "items entered here",
    };

    internal static string SummaryHtml(Pack p, IReadOnlyList<SourceStatus> statuses)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        static string M(decimal v, string cur) => $"{E(cur)} {v.ToString("N2", CultureInfo.InvariantCulture)}";
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>Tax pack</title><style>")
          .Append("body{font-family:Arial,Helvetica,sans-serif;color:#222;font-size:11pt;margin:24px}h1{font-size:18pt;margin:0 0 4px}h2{font-size:13pt;margin:22px 0 6px}")
          .Append("table{border-collapse:collapse;width:100%;margin-bottom:10px}th,td{border-bottom:1px solid #ccc;padding:4px 6px;text-align:left}td.n,th.n{text-align:right}")
          .Append(".note{border:1px solid #999;padding:8px;margin:12px 0;font-weight:bold}.muted{color:#555}tr.sub td{font-weight:bold}</style></head><body>");
        sb.Append($"<h1>Tax pack {E(p.Year.Label)}</h1><p class=\"muted\">{p.Year.Start:d MMMM yyyy} to {p.Year.End:d MMMM yyyy}</p>");
        sb.Append($"<p class=\"note\">{E(Disclaimer)}</p>");
        sb.Append("<p class=\"muted\">Included: ").Append(string.Join(", ", p.Sources.Select(s => $"{s.Included} {SourceName(s.Source, s.Included)}")))
          .Append(p.DuplicatesSkipped > 0 ? $"; {p.DuplicatesSkipped} duplicate{(p.DuplicatesSkipped == 1 ? "" : "s")} across sources left out" : "").Append(".</p>");
        foreach (var st in statuses.Where(x => x.State != "ok" && x.Note != null).DistinctBy(x => x.Note))
            sb.Append($"<p class=\"muted\">{E(st.Note)}</p>");
        if (p.Totals.Count == 0) sb.Append("<p>No spending recorded in this year.</p>");
        foreach (var t in p.Totals)
        {
            var cur = t.Currency.Length == 0 ? "(no currency)" : t.Currency;
            sb.Append($"<h2>Totals in {E(cur)}</h2><table><tr><th>Category</th><th>Deductible / business</th><th class=\"n\">Items</th><th class=\"n\">Total</th></tr>");
            foreach (var c in t.ByCategory)
                sb.Append($"<tr><td>{E(c.Category)}</td><td>{(c.Deductible ? "Yes" : "")}</td><td class=\"n\">{c.Count}</td><td class=\"n\">{M(c.Total, t.Currency)}</td></tr>");
            sb.Append($"<tr class=\"sub\"><td>Deductible subtotal</td><td></td><td></td><td class=\"n\">{M(t.DeductibleTotal, t.Currency)}</td></tr>");
            sb.Append($"<tr class=\"sub\"><td>All spending</td><td></td><td class=\"n\">{t.Count}</td><td class=\"n\">{M(t.Total, t.Currency)}</td></tr></table>");
        }
        sb.Append("<h2>Appendix: every item</h2><table><tr><th>Date</th><th>Merchant</th><th>Category</th><th>Source</th><th class=\"n\">Amount</th></tr>");
        foreach (var i in p.Items)
            sb.Append($"<tr><td>{E(i.Date)}</td><td>{E(i.Merchant)}</td><td>{E(i.Category)}{(i.Deductible ? " *" : "")}</td><td>{E(SourceName(i.Source, 1))}</td><td class=\"n\">{M(i.Amount, i.Currency)}</td></tr>");
        sb.Append("</table><p class=\"muted\">* counted as deductible or business.</p>");
        sb.Append($"<p class=\"note\">{E(Disclaimer)}</p></body></html>");
        return sb.ToString();
    }

    // ── Optional AI note ────────────────────────────────────────────────────

    /// <summary>General information on which spending categories commonly matter where the user's tax year preset points. Clearly not advice.</summary>
    [HttpPost("note")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Note(CancellationToken ct)
    {
        var s = await LoadSettingsAsync(ct);
        var preset = TaxYear.Presets.FirstOrDefault(p => p.Key == s.Preset);
        var where = preset?.Country ?? "the user's country (unknown; keep it general)";
        try
        {
            var text = await _ai.CompleteAsync(UserId, "tax-pack.note",
                "You write short, plain-language general information about personal and small-business record keeping for tax time. " +
                "Never give advice for the reader's situation, never state rates or thresholds, and say an accountant or the tax authority has the final word. " +
                "Use 4 to 6 short bullet points in Markdown, then one closing sentence. No links, no HTML.",
                $"Country: {where}. The person's spending categories are: {string.Join(", ", s.Categories.Select(c => c.Name))}. " +
                "Which of these kinds of spending commonly matter for tax there (for example for self-employed people or work expenses), and what records are usually worth keeping?",
                600, ct);
            return Ok(new { note = text.Trim(), country = preset?.Country, label = "General information, not tax advice." });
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
