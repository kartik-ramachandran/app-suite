using PetCare.Api.Data;
using PetCare.Api.Services;

namespace PetCare.Api.Features;

/// <summary>
/// Writes this app's dated items into AtriumUpcoming (Source "pet-care"), per pet
/// ("pet:{id}:…"): each treatment's next due date, each medication course's last
/// day (from today on), and the yearly checkup a year after the last vet visit.
/// </summary>
public sealed class PetUpcoming : IUpcomingWriter
{
    public const string Source = "pet-care";
    private readonly AppDbContext _db;
    private readonly PetStore _store;
    public PetUpcoming(AppDbContext db, PetStore store) { _db = db; _store = store; }

    private static DateTime Today => DateTime.UtcNow.Date;

    /// <summary>The rows for one pet. Pure.</summary>
    public static List<UpcomingRow> PetRows(PetRow pet, IEnumerable<TreatmentRow> treatments, IEnumerable<MedicationRow> meds, IEnumerable<VisitRow> visits, DateTime today)
    {
        var name = pet.Name ?? "Your pet";
        var rows = new List<UpcomingRow>();
        foreach (var due in PetStore.DueItems(pet, treatments, meds, visits, today).Where(d => d.Kind != "checkup"))
            rows.Add(new UpcomingRow($"pet:{pet.Id}:{due.Kind}:{due.Id}", $"{name}: {due.Title}",
                due.Kind == "medication" ? "Medication course" : "Vaccination or treatment", due.Date, $"/?pet={pet.Id}"));
        // The checkup is listed from the last visit on, so it can be seen coming; it
        // falls due a year after that visit.
        var lastVisit = visits.Where(v => v.PetId == pet.Id).Select(v => HomeInput.ParseDate(v.VisitDate)).Where(d => d != null).Max();
        if (PetSchedule.CheckupDue(lastVisit) is { } checkup)
            rows.Add(new UpcomingRow($"pet:{pet.Id}:checkup", $"{name}: yearly checkup", "A year since the last vet visit", HomeInput.Format(checkup), $"/?pet={pet.Id}"));
        return rows.OrderBy(r => r.Date, StringComparer.Ordinal).ToList();
    }

    public async Task PetChangedAsync(string userId, int petId, CancellationToken ct = default)
    {
        var pet = (await _store.PetsAsync(userId, ct)).FirstOrDefault(p => p.Id == petId);
        var rows = pet == null ? [] : PetRows(pet, await _store.TreatmentsAsync(userId, ct), await _store.MedicationsAsync(userId, ct), await _store.VisitsAsync(userId, ct), Today);
        await AtriumUpcoming.ReplaceAsync(_db, Source, userId, $"pet:{petId}", rows, ct);
    }

    public async Task RefreshAllAsync(string userId, CancellationToken ct = default)
    {
        var pets = await _store.PetsAsync(userId, ct);
        var treatments = await _store.TreatmentsAsync(userId, ct);
        var meds = await _store.MedicationsAsync(userId, ct);
        var visits = await _store.VisitsAsync(userId, ct);
        await AtriumUpcoming.ReplaceAllAsync(_db, Source, userId, pets.SelectMany(p => PetRows(p, treatments, meds, visits, Today)).ToList(), ct);
    }
}
