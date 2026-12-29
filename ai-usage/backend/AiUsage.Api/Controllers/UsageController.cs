using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using AiUsage.Api.Data;
using AiUsage.Api.Features;

namespace AiUsage.Api.Controllers;

/// <summary>
/// AI tokens and estimated cost across the Atrium apps, by day, app, feature,
/// provider and model, with a CSV export. Costs are estimates from the price
/// table in <see cref="ModelPricing"/> plus the user's own prices.
/// </summary>
[Authorize]
[ApiController]
[Route("api/usage")]
public sealed class UsageController : ControllerBase
{
    private const int MaxDays = 366;
    public const string EstimateNote = "Costs are estimates at list prices from the price table in this app, not a bill.";

    private readonly AppDbContext _db;
    private readonly UsageSources _sources;
    public UsageController(AppDbContext db, UsageSources sources) { _db = db; _sources = sources; }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    public static (DateTime From, DateTime To)? Range(string? from, string? to, int? days, DateTime today)
    {
        if (!string.IsNullOrEmpty(from) || !string.IsNullOrEmpty(to))
        {
            if (!DateTime.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ||
                !DateTime.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ||
                t < f || (t - f).TotalDays >= MaxDays)
                return null;
            return (f, t);
        }
        var n = Math.Clamp(days ?? 30, 1, MaxDays);
        return (today.AddDays(1 - n), today);
    }

    // ── Prices ──────────────────────────────────────────────────────────────

    private sealed class PriceRow
    {
        public int Id { get; set; }
        public string Model { get; set; } = "";
        public double InputPerMillion { get; set; }
        public double OutputPerMillion { get; set; }
        public string? Notes { get; set; }
    }

    private Task<List<PriceRow>> OwnPricesAsync(CancellationToken ct) =>
        _db.Database.SqlQuery<PriceRow>($@"SELECT ""Id"", ""Model"", ""InputPerMillion"", ""OutputPerMillion"", ""Notes"" FROM ""ModelPriceOverrides"" WHERE ""UserId""={UserId} ORDER BY ""Model""").ToListAsync(ct);

    private async Task<UsageAggregator> AggregatorAsync(CancellationToken ct)
    {
        var own = (await OwnPricesAsync(ct)).GroupBy(p => p.Model, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => new ModelPrice((decimal)g.Last().InputPerMillion, (decimal)g.Last().OutputPerMillion), StringComparer.OrdinalIgnoreCase);
        return new UsageAggregator(own);
    }

    private static object PriceView(PriceRow p) => new { p.Id, p.Model, inputPerMillion = (decimal)p.InputPerMillion, outputPerMillion = (decimal)p.OutputPerMillion, p.Notes };

    [HttpGet("prices")]
    public async Task<IActionResult> Prices(CancellationToken ct) => Ok(new
    {
        reviewed = ModelPricing.Reviewed,
        note = EstimateNote,
        own = (await OwnPricesAsync(ct)).Select(PriceView),
        builtIn = ModelPricing.All.OrderBy(kv => kv.Value.Provider).ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new { model = kv.Key, provider = kv.Value.Provider, kv.Value.InputPerMillion, kv.Value.OutputPerMillion }),
    });

    public sealed class PriceInput
    {
        public string? Model { get; set; }
        public decimal? InputPerMillion { get; set; }
        public decimal? OutputPerMillion { get; set; }
        public string? Notes { get; set; }
    }

    private static string? Validate(PriceInput i, bool creating)
    {
        if (creating && (i.Model == null || i.InputPerMillion == null || i.OutputPerMillion == null)) return "Enter the model and both prices.";
        if (i.Model != null && (i.Model.Trim().Length is 0 or > 100)) return "The model name must be 1 to 100 characters.";
        if (i.InputPerMillion is < 0 or > 10_000 || i.OutputPerMillion is < 0 or > 10_000) return "Prices are per million tokens, between 0 and 10,000.";
        if (i.Notes is { Length: > 300 }) return "Notes are limited to 300 characters.";
        return null;
    }

    private async Task<PriceRow?> PriceAsync(int id, CancellationToken ct) =>
        (await _db.Database.SqlQuery<PriceRow>($@"SELECT ""Id"", ""Model"", ""InputPerMillion"", ""OutputPerMillion"", ""Notes"" FROM ""ModelPriceOverrides"" WHERE ""Id""={id} AND ""UserId""={UserId}").ToListAsync(ct)).FirstOrDefault();

    [HttpGet("prices/{id:int}")]
    public async Task<IActionResult> GetPrice(int id, CancellationToken ct) =>
        await PriceAsync(id, ct) is PriceRow p ? Ok(PriceView(p)) : NotFound(new { message = "Price not found." });

    [HttpPost("prices")]
    public async Task<IActionResult> CreatePrice([FromBody] PriceInput input, CancellationToken ct)
    {
        if (Validate(input, true) is string error) return BadRequest(new { message = error });
        var model = input.Model!.Trim();
        if ((await OwnPricesAsync(ct)).Any(p => string.Equals(p.Model, model, StringComparison.OrdinalIgnoreCase)))
            return BadRequest(new { message = "You already set a price for that model. Edit it instead." });
        var now = DateTime.UtcNow.ToString("o");
        var ids = await _db.Database.SqlQuery<int>($@"
            INSERT INTO ""ModelPriceOverrides"" (""UserId"", ""Model"", ""InputPerMillion"", ""OutputPerMillion"", ""Notes"", ""CreatedAt"", ""UpdatedAt"")
            VALUES ({UserId}, {model}, {(double)input.InputPerMillion!.Value}, {(double)input.OutputPerMillion!.Value}, {input.Notes}, {now}, {now})
            RETURNING ""Id"" AS ""Value""").ToListAsync(ct);
        return await GetPrice(ids.First(), ct);
    }

    [HttpPut("prices/{id:int}")]
    public async Task<IActionResult> UpdatePrice(int id, [FromBody] PriceInput input, CancellationToken ct)
    {
        if (await PriceAsync(id, ct) == null) return NotFound(new { message = "Price not found." });
        if (Validate(input, false) is string error) return BadRequest(new { message = error });
        double? inp = input.InputPerMillion is decimal a ? (double)a : null;
        double? outp = input.OutputPerMillion is decimal b ? (double)b : null;
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""ModelPriceOverrides"" SET ""Model""=COALESCE({input.Model?.Trim()}, ""Model""), ""InputPerMillion""=COALESCE({inp}, ""InputPerMillion""),
                ""OutputPerMillion""=COALESCE({outp}, ""OutputPerMillion""), ""Notes""=COALESCE({input.Notes}, ""Notes""), ""UpdatedAt""={DateTime.UtcNow.ToString("o")}
            WHERE ""Id""={id} AND ""UserId""={UserId}", ct);
        return await GetPrice(id, ct);
    }

    [HttpDelete("prices/{id:int}")]
    public async Task<IActionResult> DeletePrice(int id, CancellationToken ct) =>
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""ModelPriceOverrides"" WHERE ""Id""={id} AND ""UserId""={UserId}", ct) > 0
            ? Ok(new { message = "Removed." })
            : NotFound(new { message = "Price not found." });

    // ── Usage ───────────────────────────────────────────────────────────────

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? days, CancellationToken ct)
    {
        if (Range(from, to, days, DateTime.UtcNow.Date) is not var (f, t)) return BadRequest(new { message = $"Use from and to as yyyy-MM-dd, at most {MaxDays} days apart." });
        var read = await _sources.ReadAsync(UserId, f, t, ct);
        var agg = await AggregatorAsync(ct);
        var rows = read.Rows;
        string AppTitle(UsageRow r) => UsageSources.TitleOf(r.App);
        return Ok(new
        {
            from = f.ToString("yyyy-MM-dd"),
            to = t.ToString("yyyy-MM-dd"),
            sharesOtherApps = read.Shared,
            note = EstimateNote,
            pricesReviewed = ModelPricing.Reviewed,
            apps = read.Apps,
            totals = agg.Totals(rows),
            byDay = agg.ByDay(rows, f, t),
            byApp = agg.By(rows, r => r.App, AppTitle),
            byFeature = agg.By(rows, r => $"{r.App}:{r.Feature ?? "other"}", r => $"{AppTitle(r)} · {r.Feature ?? "other"}"),
            byProvider = agg.By(rows, r => r.Provider ?? "unknown"),
            byModel = agg.By(rows, UsageAggregator.ModelKey),
            unpricedModels = rows.Where(r => r.TotalTokens > 0 && !agg.IsPriced(r)).Select(r => r.Model ?? "default").Distinct().OrderBy(m => m).ToList(),
        });
    }

    [HttpGet("csv")]
    public async Task<IActionResult> Csv([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? days, CancellationToken ct)
    {
        if (Range(from, to, days, DateTime.UtcNow.Date) is not var (f, t)) return BadRequest(new { message = $"Use from and to as yyyy-MM-dd, at most {MaxDays} days apart." });
        var read = await _sources.ReadAsync(UserId, f, t, ct);
        var agg = await AggregatorAsync(ct);
        var sb = new StringBuilder();
        sb.AppendLine("date,app,feature,provider,model,calls,input_tokens,output_tokens,total_tokens,estimated_cost_usd");
        foreach (var r in read.Rows.OrderBy(r => r.Day).ThenBy(r => r.App).ThenBy(r => r.Feature).ThenBy(r => r.Model))
            sb.AppendJoin(',', Cell(r.Day), Cell(UsageSources.TitleOf(r.App)), Cell(r.Feature), Cell(r.Provider), Cell(r.Model),
                r.Calls, r.InputTokens, r.OutputTokens, r.TotalTokens, agg.Cost(r).ToString("0.######", CultureInfo.InvariantCulture)).AppendLine();
        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"ai-usage-{f:yyyy-MM-dd}-to-{t:yyyy-MM-dd}.csv");
    }

    /// <summary>A CSV cell: quoted when needed, and a leading = + - @ neutralised so a spreadsheet never runs it as a formula.</summary>
    public static string Cell(string? v)
    {
        var s = v ?? "";
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }
}
