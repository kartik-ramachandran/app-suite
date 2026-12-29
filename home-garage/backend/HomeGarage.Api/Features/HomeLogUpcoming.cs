using HomeGarage.Api.Data;
using HomeGarage.Api.Services;

namespace HomeGarage.Api.Features;

/// <summary>
/// Writes this app's dated items into AtriumUpcoming (Source "home-garage"):
/// each vehicle's registration, inspection, insurance renewal and next service
/// ("vehicle:{id}:{kind}"), and each home job's next due date ("task:{id}").
/// </summary>
public sealed class HomeLogUpcoming : IUpcomingWriter
{
    public const string Source = "home-garage";
    private readonly AppDbContext _db;
    private readonly HomeLogStore _store;
    public HomeLogUpcoming(AppDbContext db, HomeLogStore store) { _db = db; _store = store; }

    private static DateTime Today => DateTime.UtcNow.Date;

    public static string VehicleName(VehicleRow v)
    {
        var name = v.Name ?? string.Join(' ', new[] { v.Make, v.Model }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return string.IsNullOrWhiteSpace(name) ? "Vehicle" : name;
    }

    /// <summary>The rows for one vehicle. Pure.</summary>
    public static List<UpcomingRow> VehicleRows(VehicleRow v, IReadOnlyList<ServiceRecordRow> services, IReadOnlyList<OdometerRow> readings, DateTime today)
    {
        var name = VehicleName(v);
        var next = HomeLogStore.NextServiceFor(v, services, readings, today);
        return HomeLogStore.DueItems(v, next).Select(due => new UpcomingRow(
            $"vehicle:{v.Id}:{due.Kind}",
            $"{name}: {due.Label.ToLowerInvariant()}",
            due.Kind switch
            {
                "registration" => v.Plate is { Length: > 0 } p ? $"Registration renewal · {p}" : "Registration renewal",
                "inspection" => "Inspection (WOF, MOT…) expires",
                "insurance" => v.Insurer is { Length: > 0 } i ? $"Insurance renewal · {i}" : "Insurance renewal",
                _ => next.DueOdometer is { } o && next.By == "distance"
                    ? $"Service due at {o:N0} {v.DistanceUnit ?? "km"}{(next.DistanceDateEstimated ? " (date estimated)" : "")}"
                    : "Service due",
            },
            due.Date, $"/?vehicle={v.Id}")).ToList();
    }

    /// <summary>The row for one home job, if it has a due date. Pure.</summary>
    public static List<UpcomingRow> TaskRows(MaintenanceTaskRow t) =>
        HomeInput.Date(t.NextDue) is { } d
            ? [new UpcomingRow($"task:{t.Id}", t.Name ?? "Home maintenance",
                t.EveryMonths is > 0 ? $"Every {t.EveryMonths} month{(t.EveryMonths == 1 ? "" : "s")}" : "Home maintenance", d, "/?tab=home")]
            : [];

    public async Task VehicleChangedAsync(string userId, int vehicleId, CancellationToken ct = default)
    {
        var v = await _store.VehicleAsync(userId, vehicleId, ct);
        var rows = v == null ? [] : VehicleRows(v, await _store.ServicesAsync(userId, ct), await _store.ReadingsAsync(userId, ct), Today);
        await AtriumUpcoming.ReplaceAsync(_db, Source, userId, $"vehicle:{vehicleId}", rows, ct);
    }

    public async Task TaskChangedAsync(string userId, int taskId, CancellationToken ct = default)
    {
        var t = (await _store.TasksAsync(userId, ct)).FirstOrDefault(x => x.Id == taskId);
        await AtriumUpcoming.ReplaceAsync(_db, Source, userId, $"task:{taskId}", t == null ? [] : TaskRows(t), ct);
    }

    public async Task RefreshAllAsync(string userId, CancellationToken ct = default)
    {
        var vehicles = await _store.VehiclesAsync(userId, ct);
        var services = await _store.ServicesAsync(userId, ct);
        var readings = await _store.ReadingsAsync(userId, ct);
        var rows = vehicles.SelectMany(v => VehicleRows(v, services, readings, Today))
            .Concat((await _store.TasksAsync(userId, ct)).SelectMany(TaskRows)).ToList();
        await AtriumUpcoming.ReplaceAllAsync(_db, Source, userId, rows, ct);
    }
}
