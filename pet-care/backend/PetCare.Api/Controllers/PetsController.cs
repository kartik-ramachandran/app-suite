using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PetCare.Api.Data;
using PetCare.Api.Services;

using PetCare.Api.Features;

namespace PetCare.Api.Controllers;

/// <summary>
/// Pet Care: each pet's vaccinations and treatments, vet visits, medications and
/// weight. A photographed vet record only prefills a form; the AI transcribes,
/// it never advises.
/// </summary>
[Authorize]
[ApiController]
[Route("api/pets")]
public sealed class PetsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly PetStore _store;
    private readonly AzureVisionService _vision;
    private readonly PetUpcoming _upcoming;
    private readonly ILogger<PetsController> _logger;
    private const int PhotoRequestLimit = 4_500_000;

    public PetsController(AppDbContext db, PetStore store, AzureVisionService vision, PetUpcoming upcoming, ILogger<PetsController> logger)
    { _db = db; _store = store; _vision = vision; _upcoming = upcoming; _logger = logger; }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private static DateTime Today => DateTime.UtcNow.Date;
    private static string Now => DateTime.UtcNow.ToString("o");
    private static readonly string[] Schedules = ["daily", "twice-daily", "every-n-days", "custom"];
    private static readonly string[] Kinds = ["vaccine", "flea", "worming", "other"];

    // ── Pets ────────────────────────────────────────────────────────────────

    [HttpGet]
    public async Task<IActionResult> List()
    {
        var pets = await _store.PetsAsync(UserId);
        var treatments = await _store.TreatmentsAsync(UserId);
        var meds = await _store.MedicationsAsync(UserId);
        var visits = await _store.VisitsAsync(UserId);
        return Ok(pets.Select(p => PetView(p, PetStore.DueItems(p, treatments, meds, visits, Today))));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var pet = (await _store.PetsAsync(UserId)).FirstOrDefault(p => p.Id == id);
        if (pet == null) return NotFound(new { message = "Pet not found." });
        var treatments = (await _store.TreatmentsAsync(UserId)).Where(t => t.PetId == id).ToList();
        var meds = (await _store.MedicationsAsync(UserId)).Where(m => m.PetId == id).ToList();
        var visits = (await _store.VisitsAsync(UserId)).Where(v => v.PetId == id).ToList();
        var doses = await _store.DosesAsync(UserId);
        var weights = (await _store.WeightsAsync(UserId)).Where(w => w.PetId == id);
        return Ok(new
        {
            pet = PetView(pet, PetStore.DueItems(pet, treatments, meds, visits, Today)),
            treatments,
            visits = visits.Select(VisitView),
            medications = meds.Select(m => new
            {
                m.Id, m.PetId, m.Name, m.Dose, m.Schedule, m.EveryDays, m.Times, m.StartDate, m.EndDate, m.Notes,
                doses = doses.Where(d => d.MedicationId == m.Id).Take(20),
            }),
            weights,
        });
    }

    [RequestSizeLimit(PhotoRequestLimit)]
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] PetRequest req)
    {
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var count = (await _db.Database.SqlQuery<CountRow>($@"SELECT CAST(COUNT(*) AS INTEGER) AS ""Value"" FROM ""Pets"" WHERE ""UserId""={UserId}").ToListAsync()).First().Value;
        if (count >= 50) return BadRequest(new { message = "That's the most pets one account can hold." });
        var now = Now;
        var image = HomeInput.IsDataImage(req.ImageData) ? req.ImageData : null;
        var id = (await _db.Database.SqlQuery<IdRow>($@"
            INSERT INTO ""Pets"" (""UserId"", ""Name"", ""Species"", ""Breed"", ""Sex"", ""BirthDate"", ""Microchip"", ""VetClinic"", ""VetPhone"", ""InsurancePolicy"", ""Notes"", ""ImageData"", ""CreatedAt"", ""UpdatedAt"")
            VALUES ({UserId}, {HomeInput.Text(req.Name, 80)}, {HomeInput.Text(req.Species, 60)}, {HomeInput.Text(req.Breed, 80)}, {HomeInput.Text(req.Sex, 20)},
                {HomeInput.Date(req.BirthDate)}, {HomeInput.Text(req.Microchip, 40)}, {HomeInput.Text(req.VetClinic, 120)}, {HomeInput.Text(req.VetPhone, 40)},
                {HomeInput.Text(req.InsurancePolicy, 200)}, {HomeInput.Text(req.Notes, 2000)}, {image}, {now}, {now})
            RETURNING ""Id""").ToListAsync()).First().Id;
        await _upcoming.PetChangedAsync(UserId, id);
        return await Get(id);
    }

    [RequestSizeLimit(PhotoRequestLimit)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] PetRequest req)
    {
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""Pets"" SET ""Name""={HomeInput.Text(req.Name, 80)}, ""Species""={HomeInput.Text(req.Species, 60)}, ""Breed""={HomeInput.Text(req.Breed, 80)},
                ""Sex""={HomeInput.Text(req.Sex, 20)}, ""BirthDate""={HomeInput.Date(req.BirthDate)}, ""Microchip""={HomeInput.Text(req.Microchip, 40)},
                ""VetClinic""={HomeInput.Text(req.VetClinic, 120)}, ""VetPhone""={HomeInput.Text(req.VetPhone, 40)}, ""InsurancePolicy""={HomeInput.Text(req.InsurancePolicy, 200)},
                ""Notes""={HomeInput.Text(req.Notes, 2000)}, ""UpdatedAt""={Now}
            WHERE ""Id""={id} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Pet not found." });
        if (HomeInput.IsDataImage(req.ImageData))
            await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""Pets"" SET ""ImageData""={req.ImageData} WHERE ""Id""={id} AND ""UserId""={UserId}");
        else if (req.RemoveImage)
            await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""Pets"" SET ""ImageData""=NULL WHERE ""Id""={id} AND ""UserId""={UserId}");
        await _upcoming.PetChangedAsync(UserId, id);
        return await Get(id);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""Pets"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Pet not found." });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""PetMedicationDoses"" WHERE ""UserId""={UserId} AND ""MedicationId"" IN (SELECT ""Id"" FROM ""PetMedications"" WHERE ""PetId""={id} AND ""UserId""={UserId})");
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""PetMedications"" WHERE ""PetId""={id} AND ""UserId""={UserId}");
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""PetTreatments"" WHERE ""PetId""={id} AND ""UserId""={UserId}");
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""PetVisits"" WHERE ""PetId""={id} AND ""UserId""={UserId}");
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""PetWeights"" WHERE ""PetId""={id} AND ""UserId""={UserId}");
        await _upcoming.PetChangedAsync(UserId, id);
        return Ok(new { message = "Pet removed." });
    }

    /// <summary>The photo of one of the signed-in user's pets.</summary>
    [HttpGet("{id:int}/image")]
    public async Task<IActionResult> Image(int id)
    {
        var row = (await _db.Database.SqlQuery<ImageRow>($@"SELECT ""ImageData"" FROM ""Pets"" WHERE ""Id""={id} AND ""UserId""={UserId}").ToListAsync()).FirstOrDefault();
        return StoredImages.Serve(this, "pet", id, row?.ImageData);
    }

    /// <summary>The pet a treatment, visit or medication of the signed-in user belongs to, or null.</summary>
    private async Task<int?> PetOf(string table, int rowId)
    {
        FormattableString sql = table switch
        {
            "PetTreatments" => (FormattableString)$@"SELECT ""PetId"" AS ""Id"" FROM ""PetTreatments"" WHERE ""Id""={rowId} AND ""UserId""={UserId}",
            "PetVisits" => (FormattableString)$@"SELECT ""PetId"" AS ""Id"" FROM ""PetVisits"" WHERE ""Id""={rowId} AND ""UserId""={UserId}",
            "PetMedications" => (FormattableString)$@"SELECT ""PetId"" AS ""Id"" FROM ""PetMedications"" WHERE ""Id""={rowId} AND ""UserId""={UserId}",
            _ => throw new ArgumentOutOfRangeException(nameof(table)),
        };
        return (await _db.Database.SqlQuery<IdRow>(sql).ToListAsync()).FirstOrDefault()?.Id;
    }

    private async Task<bool> OwnsPet(int petId) =>
        (await _db.Database.SqlQuery<CountRow>($@"SELECT CAST(COUNT(*) AS INTEGER) AS ""Value"" FROM ""Pets"" WHERE ""Id""={petId} AND ""UserId""={UserId}").ToListAsync()).First().Value > 0;

    // ── Vaccinations and treatments ────────────────────────────────────────

    [HttpPost("{id:int}/treatments")]
    public async Task<IActionResult> AddTreatment(int id, [FromBody] TreatmentRequest req)
    {
        if (!await OwnsPet(id)) return NotFound(new { message = "Pet not found." });
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var (unit, next) = TreatmentDates(req);
        var newId = (await _db.Database.SqlQuery<IdRow>($@"
            INSERT INTO ""PetTreatments"" (""UserId"", ""PetId"", ""Kind"", ""Name"", ""DateGiven"", ""IntervalValue"", ""IntervalUnit"", ""NextDue"", ""Notes"", ""CreatedAt"")
            VALUES ({UserId}, {id}, {Kind(req.Kind)}, {HomeInput.Text(req.Name, 120)}, {HomeInput.Date(req.DateGiven)}, {HomeInput.Whole(req.IntervalValue, 1, 520)},
                {unit}, {next}, {HomeInput.Text(req.Notes, 1000)}, {Now})
            RETURNING ""Id""").ToListAsync()).First().Id;
        await _upcoming.PetChangedAsync(UserId, id);
        return Ok((await _store.TreatmentsAsync(UserId)).First(t => t.Id == newId));
    }

    [HttpPut("treatments/{tid:int}")]
    public async Task<IActionResult> UpdateTreatment(int tid, [FromBody] TreatmentRequest req)
    {
        if (await PetOf("PetTreatments", tid) is not { } petId) return NotFound(new { message = "Treatment not found." });
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var (unit, next) = TreatmentDates(req);
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""PetTreatments"" SET ""Kind""={Kind(req.Kind)}, ""Name""={HomeInput.Text(req.Name, 120)}, ""DateGiven""={HomeInput.Date(req.DateGiven)},
                ""IntervalValue""={HomeInput.Whole(req.IntervalValue, 1, 520)}, ""IntervalUnit""={unit}, ""NextDue""={next}, ""Notes""={HomeInput.Text(req.Notes, 1000)}
            WHERE ""Id""={tid} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Treatment not found." });
        await _upcoming.PetChangedAsync(UserId, petId);
        return Ok((await _store.TreatmentsAsync(UserId)).First(t => t.Id == tid));
    }

    [HttpDelete("treatments/{tid:int}")]
    public async Task<IActionResult> DeleteTreatment(int tid)
    {
        if (await PetOf("PetTreatments", tid) is not { } petId) return NotFound(new { message = "Treatment not found." });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""PetTreatments"" WHERE ""Id""={tid} AND ""UserId""={UserId}");
        await _upcoming.PetChangedAsync(UserId, petId);
        return Ok(new { message = "Treatment removed." });
    }

    /// <summary>The unit, and the next due date: as given, else from the date given and the interval.</summary>
    private static (string Unit, string? Next) TreatmentDates(TreatmentRequest req)
    {
        var unit = PetSchedule.Units.Contains(req.IntervalUnit) ? req.IntervalUnit! : "months";
        var next = HomeInput.ParseDate(req.NextDue) ?? PetSchedule.NextDue(HomeInput.ParseDate(req.DateGiven), HomeInput.Whole(req.IntervalValue, 1, 520), unit);
        return (unit, next is { } n ? HomeInput.Format(n) : null);
    }

    private static string Kind(string? k) => Kinds.Contains(k) ? k! : "other";

    // ── Vet visits ──────────────────────────────────────────────────────────

    [RequestSizeLimit(PhotoRequestLimit)]
    [HttpPost("{id:int}/visits")]
    public async Task<IActionResult> AddVisit(int id, [FromBody] VisitRequest req)
    {
        if (!await OwnsPet(id)) return NotFound(new { message = "Pet not found." });
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var image = HomeInput.IsDataImage(req.ImageData) ? req.ImageData : null;
        var newId = (await _db.Database.SqlQuery<IdRow>($@"
            INSERT INTO ""PetVisits"" (""UserId"", ""PetId"", ""VisitDate"", ""Reason"", ""Diagnosis"", ""Cost"", ""Currency"", ""Notes"", ""ImageData"", ""CreatedAt"")
            VALUES ({UserId}, {id}, {HomeInput.Date(req.VisitDate)}, {HomeInput.Text(req.Reason, 300)}, {HomeInput.Text(req.Diagnosis, 1000)},
                {HomeInput.Money(req.Cost)}, {HomeInput.Currency(req.Currency)}, {HomeInput.Text(req.Notes, 2000)}, {image}, {Now})
            RETURNING ""Id""").ToListAsync()).First().Id;
        await _upcoming.PetChangedAsync(UserId, id);
        return Ok(VisitView((await _store.VisitsAsync(UserId)).First(v => v.Id == newId)));
    }

    [RequestSizeLimit(PhotoRequestLimit)]
    [HttpPut("visits/{vid:int}")]
    public async Task<IActionResult> UpdateVisit(int vid, [FromBody] VisitRequest req)
    {
        if (await PetOf("PetVisits", vid) is not { } petId) return NotFound(new { message = "Visit not found." });
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""PetVisits"" SET ""VisitDate""={HomeInput.Date(req.VisitDate)}, ""Reason""={HomeInput.Text(req.Reason, 300)}, ""Diagnosis""={HomeInput.Text(req.Diagnosis, 1000)},
                ""Cost""={HomeInput.Money(req.Cost)}, ""Currency""={HomeInput.Currency(req.Currency)}, ""Notes""={HomeInput.Text(req.Notes, 2000)}
            WHERE ""Id""={vid} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Visit not found." });
        if (HomeInput.IsDataImage(req.ImageData))
            await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""PetVisits"" SET ""ImageData""={req.ImageData} WHERE ""Id""={vid} AND ""UserId""={UserId}");
        else if (req.RemoveImage)
            await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""PetVisits"" SET ""ImageData""=NULL WHERE ""Id""={vid} AND ""UserId""={UserId}");
        await _upcoming.PetChangedAsync(UserId, petId);
        return Ok(VisitView((await _store.VisitsAsync(UserId)).First(v => v.Id == vid)));
    }

    [HttpDelete("visits/{vid:int}")]
    public async Task<IActionResult> DeleteVisit(int vid)
    {
        if (await PetOf("PetVisits", vid) is not { } petId) return NotFound(new { message = "Visit not found." });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""PetVisits"" WHERE ""Id""={vid} AND ""UserId""={UserId}");
        await _upcoming.PetChangedAsync(UserId, petId);
        return Ok(new { message = "Visit removed." });
    }

    /// <summary>The document photo of one of the signed-in user's vet visits.</summary>
    [HttpGet("visits/{vid:int}/image")]
    public async Task<IActionResult> VisitImage(int vid)
    {
        var row = (await _db.Database.SqlQuery<ImageRow>($@"SELECT ""ImageData"" FROM ""PetVisits"" WHERE ""Id""={vid} AND ""UserId""={UserId}").ToListAsync()).FirstOrDefault();
        return StoredImages.Serve(this, "visit", vid, row?.ImageData);
    }

    /// <summary>Transcribe a vet record into suggested visit and treatment values. Saves nothing.</summary>
    [HttpPost("scan")]
    [EnableRateLimiting("ai-generation")]
    [RequestSizeLimit(PhotoRequestLimit)]
    public Task<IActionResult> Scan([FromBody] PetPhotoRequest req) =>
        HomeVision.RunAsync(this, _vision, _logger, req.ImageData, PetScan.Prompt(HomeInput.Format(Today)), "Transcribe this vet record.", PetScan.Parse, 1200);

    // ── Medications ─────────────────────────────────────────────────────────

    [HttpPost("{id:int}/medications")]
    public async Task<IActionResult> AddMedication(int id, [FromBody] MedicationRequest req)
    {
        if (!await OwnsPet(id)) return NotFound(new { message = "Pet not found." });
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var newId = (await _db.Database.SqlQuery<IdRow>($@"
            INSERT INTO ""PetMedications"" (""UserId"", ""PetId"", ""Name"", ""Dose"", ""Schedule"", ""EveryDays"", ""Times"", ""StartDate"", ""EndDate"", ""Notes"", ""CreatedAt"")
            VALUES ({UserId}, {id}, {HomeInput.Text(req.Name, 120)}, {HomeInput.Text(req.Dose, 120)}, {req.Schedule}, {HomeInput.Whole(req.EveryDays, 1, 365)},
                {Times(req.Times)}, {HomeInput.Date(req.StartDate) ?? HomeInput.Format(Today)}, {HomeInput.Date(req.EndDate)}, {HomeInput.Text(req.Notes, 1000)}, {Now})
            RETURNING ""Id""").ToListAsync()).First().Id;
        await _upcoming.PetChangedAsync(UserId, id);
        return Ok((await _store.MedicationsAsync(UserId)).First(m => m.Id == newId));
    }

    [HttpPut("medications/{mid:int}")]
    public async Task<IActionResult> UpdateMedication(int mid, [FromBody] MedicationRequest req)
    {
        if (await PetOf("PetMedications", mid) is not { } petId) return NotFound(new { message = "Medication not found." });
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""PetMedications"" SET ""Name""={HomeInput.Text(req.Name, 120)}, ""Dose""={HomeInput.Text(req.Dose, 120)}, ""Schedule""={req.Schedule},
                ""EveryDays""={HomeInput.Whole(req.EveryDays, 1, 365)}, ""Times""={Times(req.Times)}, ""StartDate""={HomeInput.Date(req.StartDate) ?? HomeInput.Format(Today)},
                ""EndDate""={HomeInput.Date(req.EndDate)}, ""Notes""={HomeInput.Text(req.Notes, 1000)}
            WHERE ""Id""={mid} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Medication not found." });
        await _upcoming.PetChangedAsync(UserId, petId);
        return Ok((await _store.MedicationsAsync(UserId)).First(m => m.Id == mid));
    }

    [HttpDelete("medications/{mid:int}")]
    public async Task<IActionResult> DeleteMedication(int mid)
    {
        if (await PetOf("PetMedications", mid) is not { } petId) return NotFound(new { message = "Medication not found." });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""PetMedications"" WHERE ""Id""={mid} AND ""UserId""={UserId}");
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""PetMedicationDoses"" WHERE ""MedicationId""={mid} AND ""UserId""={UserId}");
        await _upcoming.PetChangedAsync(UserId, petId);
        return Ok(new { message = "Medication removed." });
    }

    /// <summary>Log a dose as given. <c>givenAt</c> is the owner's local time, yyyy-MM-ddTHH:mm.</summary>
    [HttpPost("medications/{mid:int}/doses")]
    public async Task<IActionResult> GiveDose(int mid, [FromBody] DoseRequest req)
    {
        var owns = (await _db.Database.SqlQuery<CountRow>($@"SELECT CAST(COUNT(*) AS INTEGER) AS ""Value"" FROM ""PetMedications"" WHERE ""Id""={mid} AND ""UserId""={UserId}").ToListAsync()).First().Value > 0;
        if (!owns) return NotFound(new { message = "Medication not found." });
        if (!DateTime.TryParseExact(req.GivenAt, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            return BadRequest(new { message = "Give the time as yyyy-MM-ddTHH:mm." });
        var givenAt = at.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
        var newId = (await _db.Database.SqlQuery<IdRow>($@"
            INSERT INTO ""PetMedicationDoses"" (""UserId"", ""MedicationId"", ""GivenAt"", ""CreatedAt"") VALUES ({UserId}, {mid}, {givenAt}, {Now}) RETURNING ""Id""").ToListAsync()).First().Id;
        return Ok(new DoseRow { Id = newId, MedicationId = mid, GivenAt = givenAt });
    }

    [HttpDelete("doses/{did:int}")]
    public async Task<IActionResult> DeleteDose(int did)
    {
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""PetMedicationDoses"" WHERE ""Id""={did} AND ""UserId""={UserId}");
        return changed == 0 ? NotFound(new { message = "Dose not found." }) : Ok(new { message = "Dose removed." });
    }

    /// <summary>"08:00,20:00" from the given times: valid HH:mm only, sorted, at most 12.</summary>
    internal static string? Times(IEnumerable<string>? times)
    {
        var valid = (times ?? []).Select(t => t?.Trim() ?? "")
            .Where(t => TimeOnly.TryParseExact(t, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            .Distinct().Order(StringComparer.Ordinal).Take(12).ToList();
        return valid.Count == 0 ? null : string.Join(',', valid);
    }

    // ── Weight ──────────────────────────────────────────────────────────────

    [HttpPost("{id:int}/weights")]
    public async Task<IActionResult> AddWeight(int id, [FromBody] WeightRequest req)
    {
        if (!await OwnsPet(id)) return NotFound(new { message = "Pet not found." });
        if (req.Weight is not { } w || !double.IsFinite(w) || w <= 0 || w > 2000) return BadRequest(new { message = "Enter a weight." });
        if (HomeInput.IsBadDate(req.WeighedOn)) return BadRequest(new { message = "Use a valid date." });
        var unit = req.Unit == "lb" ? "lb" : "kg";
        var newId = (await _db.Database.SqlQuery<IdRow>($@"
            INSERT INTO ""PetWeights"" (""UserId"", ""PetId"", ""WeighedOn"", ""Weight"", ""Unit"", ""CreatedAt"")
            VALUES ({UserId}, {id}, {HomeInput.Date(req.WeighedOn) ?? HomeInput.Format(Today)}, {Math.Round(w, 2)}, {unit}, {Now}) RETURNING ""Id""").ToListAsync()).First().Id;
        return Ok((await _store.WeightsAsync(UserId)).First(x => x.Id == newId));
    }

    [HttpDelete("weights/{wid:int}")]
    public async Task<IActionResult> DeleteWeight(int wid)
    {
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""PetWeights"" WHERE ""Id""={wid} AND ""UserId""={UserId}");
        return changed == 0 ? NotFound(new { message = "Weight not found." }) : Ok(new { message = "Weight removed." });
    }

    // ── Shapes and validation ───────────────────────────────────────────────

    private static object PetView(PetRow p, List<PetDue> due)
    {
        var age = PetSchedule.Age(HomeInput.ParseDate(p.BirthDate), Today);
        return new
        {
            p.Id, p.Name, p.Species, p.Breed, p.Sex, p.BirthDate, p.Microchip, p.VetClinic, p.VetPhone, p.InsurancePolicy, p.Notes,
            age = age is { } a ? new { years = a.Years, months = a.Months } : null,
            imageUrl = StoredImages.Url($"/pets/{p.Id}/image", p.ImageLength),
            dueItems = due.Select(d => new { d.Kind, d.Id, d.Title, d.Date, daysAway = (HomeInput.ParseDate(d.Date)!.Value - Today).Days }),
        };
    }

    private static object VisitView(VisitRow v) => new
    {
        v.Id, v.PetId, v.VisitDate, v.Reason, v.Diagnosis, v.Cost, v.Currency, v.Notes,
        imageUrl = StoredImages.Url($"/pets/visits/{v.Id}/image", v.ImageLength),
    };

    private static string? Validate(PetRequest r)
    {
        if (HomeInput.Text(r.Name, 80) == null) return "Give your pet a name.";
        if (HomeInput.IsBadDate(r.BirthDate)) return "Use a valid birth date.";
        if (HomeInput.ParseDate(r.BirthDate) > Today) return "The birth date is in the future.";
        if (r.ImageData is { Length: > HomeInput.MaxImageChars }) return "That photo is too large.";
        if (r.ImageData is { Length: > 0 } && !HomeInput.IsDataImage(r.ImageData)) return "That photo couldn't be read.";
        return null;
    }

    private static string? Validate(TreatmentRequest r)
    {
        if (HomeInput.Text(r.Name, 120) == null) return "Name the vaccination or treatment.";
        if (HomeInput.ParseDate(r.DateGiven) == null) return "Enter the date it was given.";
        if (HomeInput.IsBadDate(r.NextDue)) return "Use a valid next due date.";
        if (r.IntervalValue != null && HomeInput.Whole(r.IntervalValue, 1, 520) == null) return "The interval must be between 1 and 520.";
        return null;
    }

    private static string? Validate(VisitRequest r)
    {
        if (HomeInput.ParseDate(r.VisitDate) == null) return "Enter the visit date.";
        if (r.Cost != null && HomeInput.Money(r.Cost) == null) return "Enter a valid cost.";
        if (r.ImageData is { Length: > HomeInput.MaxImageChars }) return "That photo is too large.";
        if (r.ImageData is { Length: > 0 } && !HomeInput.IsDataImage(r.ImageData)) return "That photo couldn't be read.";
        return null;
    }

    private static string? Validate(MedicationRequest r)
    {
        if (HomeInput.Text(r.Name, 120) == null) return "Name the medication.";
        if (!Schedules.Contains(r.Schedule)) return "Choose how often it's given.";
        if (r.Schedule == "every-n-days" && HomeInput.Whole(r.EveryDays, 1, 365) == null) return "Give the number of days between doses.";
        if (r.Schedule == "custom" && Times(r.Times) == null) return "Add at least one time of day.";
        if (HomeInput.IsBadDate(r.StartDate) || HomeInput.IsBadDate(r.EndDate)) return "Use valid dates.";
        if (HomeInput.ParseDate(r.EndDate) is { } end && HomeInput.ParseDate(r.StartDate) is { } start && end < start) return "The end date is before the start date.";
        return null;
    }

    public sealed class IdRow { public int Id { get; set; } }
    public sealed class ImageRow { public string? ImageData { get; set; } }
    public sealed class CountRow { public int Value { get; set; } }
}

public sealed class PetRequest
{
    public string? Name { get; set; }
    public string? Species { get; set; }
    public string? Breed { get; set; }
    public string? Sex { get; set; }
    public string? BirthDate { get; set; }
    public string? Microchip { get; set; }
    public string? VetClinic { get; set; }
    public string? VetPhone { get; set; }
    public string? InsurancePolicy { get; set; }
    public string? Notes { get; set; }
    public string? ImageData { get; set; }
    public bool RemoveImage { get; set; }
}

public sealed class TreatmentRequest
{
    public string? Kind { get; set; }
    public string? Name { get; set; }
    public string? DateGiven { get; set; }
    public int? IntervalValue { get; set; }
    public string? IntervalUnit { get; set; }
    /// <summary>Overrides the date worked out from the interval.</summary>
    public string? NextDue { get; set; }
    public string? Notes { get; set; }
}

public sealed class VisitRequest
{
    public string? VisitDate { get; set; }
    public string? Reason { get; set; }
    public string? Diagnosis { get; set; }
    public double? Cost { get; set; }
    public string? Currency { get; set; }
    public string? Notes { get; set; }
    public string? ImageData { get; set; }
    public bool RemoveImage { get; set; }
}

public sealed class MedicationRequest
{
    public string? Name { get; set; }
    public string? Dose { get; set; }
    /// <summary>daily | twice-daily | every-n-days | custom</summary>
    public string? Schedule { get; set; }
    public int? EveryDays { get; set; }
    /// <summary>Times of day, HH:mm.</summary>
    public List<string>? Times { get; set; }
    public string? StartDate { get; set; }
    public string? EndDate { get; set; }
    public string? Notes { get; set; }
}

public sealed class DoseRequest { public string? GivenAt { get; set; } }

public sealed class WeightRequest
{
    public string? WeighedOn { get; set; }
    public double? Weight { get; set; }
    public string? Unit { get; set; }
}

public sealed class PetPhotoRequest { public string? ImageData { get; set; } }
