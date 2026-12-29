using Microsoft.EntityFrameworkCore;
using PetCare.Api.Data;
using PetCare.Api.Services;

namespace PetCare.Api.Features;

public sealed class PetRow
{
    public int Id { get; set; }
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
    public long ImageLength { get; set; }
}

public sealed class TreatmentRow
{
    public int Id { get; set; }
    public int PetId { get; set; }
    public string? Kind { get; set; }
    public string? Name { get; set; }
    public string? DateGiven { get; set; }
    public int? IntervalValue { get; set; }
    public string? IntervalUnit { get; set; }
    public string? NextDue { get; set; }
    public string? Notes { get; set; }
}

public sealed class VisitRow
{
    public int Id { get; set; }
    public int PetId { get; set; }
    public string? VisitDate { get; set; }
    public string? Reason { get; set; }
    public string? Diagnosis { get; set; }
    public double? Cost { get; set; }
    public string? Currency { get; set; }
    public string? Notes { get; set; }
    public long ImageLength { get; set; }
}

public sealed class MedicationRow
{
    public int Id { get; set; }
    public int PetId { get; set; }
    public string? Name { get; set; }
    public string? Dose { get; set; }
    public string? Schedule { get; set; }
    public int? EveryDays { get; set; }
    public string? Times { get; set; }
    public string? StartDate { get; set; }
    public string? EndDate { get; set; }
    public string? Notes { get; set; }
}

public sealed class DoseRow
{
    public int Id { get; set; }
    public int MedicationId { get; set; }
    public string? GivenAt { get; set; }
}

public sealed class WeightRow
{
    public int Id { get; set; }
    public int PetId { get; set; }
    public string? WeighedOn { get; set; }
    public double? Weight { get; set; }
    public string? Unit { get; set; }
}

/// <summary>One dated thing to do for a pet.</summary>
public sealed record PetDue(string Kind, int Id, string Title, string Date);

/// <summary>Reads for Pet Care, always scoped to one user.</summary>
public sealed class PetStore
{
    private readonly AppDbContext _db;
    public PetStore(AppDbContext db) => _db = db;

    public Task<List<PetRow>> PetsAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<PetRow>($@"
            SELECT ""Id"", ""Name"", ""Species"", ""Breed"", ""Sex"", ""BirthDate"", ""Microchip"", ""VetClinic"", ""VetPhone"", ""InsurancePolicy"", ""Notes"",
                   COALESCE(LENGTH(""ImageData""), 0) AS ""ImageLength""
            FROM ""Pets"" WHERE ""UserId""={userId} ORDER BY ""Id""").ToListAsync(ct);

    public Task<List<TreatmentRow>> TreatmentsAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<TreatmentRow>($@"
            SELECT ""Id"", ""PetId"", ""Kind"", ""Name"", ""DateGiven"", ""IntervalValue"", ""IntervalUnit"", ""NextDue"", ""Notes""
            FROM ""PetTreatments"" WHERE ""UserId""={userId} ORDER BY ""DateGiven"" DESC, ""Id"" DESC").ToListAsync(ct);

    public Task<List<VisitRow>> VisitsAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<VisitRow>($@"
            SELECT ""Id"", ""PetId"", ""VisitDate"", ""Reason"", ""Diagnosis"", ""Cost"", ""Currency"", ""Notes"",
                   COALESCE(LENGTH(""ImageData""), 0) AS ""ImageLength""
            FROM ""PetVisits"" WHERE ""UserId""={userId} ORDER BY ""VisitDate"" DESC, ""Id"" DESC").ToListAsync(ct);

    public Task<List<MedicationRow>> MedicationsAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<MedicationRow>($@"
            SELECT ""Id"", ""PetId"", ""Name"", ""Dose"", ""Schedule"", ""EveryDays"", ""Times"", ""StartDate"", ""EndDate"", ""Notes""
            FROM ""PetMedications"" WHERE ""UserId""={userId} ORDER BY ""StartDate"" DESC, ""Id"" DESC").ToListAsync(ct);

    public Task<List<DoseRow>> DosesAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<DoseRow>($@"
            SELECT ""Id"", ""MedicationId"", ""GivenAt"" FROM ""PetMedicationDoses"" WHERE ""UserId""={userId} ORDER BY ""GivenAt"" DESC, ""Id"" DESC").ToListAsync(ct);

    public Task<List<WeightRow>> WeightsAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<WeightRow>($@"
            SELECT ""Id"", ""PetId"", ""WeighedOn"", ""Weight"", ""Unit"" FROM ""PetWeights"" WHERE ""UserId""={userId} ORDER BY ""WeighedOn"", ""Id""").ToListAsync(ct);

    /// <summary>
    /// Everything dated for one pet: treatments due, medication courses ending
    /// (from today on), and a yearly checkup when the last visit is over a year
    /// ago. Soonest first.
    /// </summary>
    internal static List<PetDue> DueItems(PetRow pet, IEnumerable<TreatmentRow> treatments, IEnumerable<MedicationRow> meds, IEnumerable<VisitRow> visits, DateTime today)
    {
        var list = new List<PetDue>();
        // Only the latest of each treatment counts: an older dose's due date was replaced by the newer one.
        foreach (var t in treatments.Where(t => t.PetId == pet.Id)
                     .GroupBy(t => (t.Name ?? "").Trim().ToLowerInvariant())
                     .Select(g => g.OrderByDescending(t => t.DateGiven, StringComparer.Ordinal).ThenByDescending(t => t.Id).First()))
            if (HomeInput.Date(t.NextDue) is { } d) list.Add(new PetDue("treatment", t.Id, $"{t.Name ?? "Treatment"} due", d));

        foreach (var m in meds.Where(m => m.PetId == pet.Id))
            if (HomeInput.ParseDate(m.EndDate) is { } end && end >= today) list.Add(new PetDue("medication", m.Id, $"{m.Name ?? "Medication"} course ends", HomeInput.Format(end)));

        var lastVisit = visits.Where(v => v.PetId == pet.Id).Select(v => HomeInput.ParseDate(v.VisitDate)).Where(d => d != null).Max();
        if (PetSchedule.CheckupDue(lastVisit) is { } checkup && lastVisit <= today.AddMonths(-12))
            list.Add(new PetDue("checkup", pet.Id, "Yearly checkup", HomeInput.Format(checkup)));

        return list.OrderBy(x => x.Date, StringComparer.Ordinal).ToList();
    }
}
