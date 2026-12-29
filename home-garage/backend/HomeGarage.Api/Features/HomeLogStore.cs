using Microsoft.EntityFrameworkCore;
using HomeGarage.Api.Data;
using HomeGarage.Api.Services;

namespace HomeGarage.Api.Features;

public sealed class VehicleRow
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public string? Make { get; set; }
    public string? Model { get; set; }
    public int? Year { get; set; }
    public string? Plate { get; set; }
    public string? Vin { get; set; }
    public string? DistanceUnit { get; set; }
    public string? RegistrationExpiry { get; set; }
    public string? InspectionExpiry { get; set; }
    public string? InsuranceRenewal { get; set; }
    public string? Insurer { get; set; }
    public int? ServiceEveryMonths { get; set; }
    public int? ServiceEveryDistance { get; set; }
    public string? Notes { get; set; }
    public string? CreatedAt { get; set; }
}

public sealed class ServiceRecordRow
{
    public int Id { get; set; }
    public int VehicleId { get; set; }
    public string? ServiceDate { get; set; }
    public int? Odometer { get; set; }
    public string? WorkDone { get; set; }
    public double? Cost { get; set; }
    public string? Currency { get; set; }
    public string? Garage { get; set; }
    public long ImageLength { get; set; }
}

public sealed class OdometerRow
{
    public int Id { get; set; }
    public int VehicleId { get; set; }
    public string? ReadingDate { get; set; }
    public int? Odometer { get; set; }
}

public sealed class MaintenanceTaskRow
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public int? EveryMonths { get; set; }
    public string? LastDone { get; set; }
    public string? NextDue { get; set; }
    public string? Notes { get; set; }
}

public sealed class TaskDoneRow
{
    public int Id { get; set; }
    public int TaskId { get; set; }
    public string? DoneOn { get; set; }
    public string? Notes { get; set; }
}

/// <summary>One dated obligation on a vehicle.</summary>
public sealed record VehicleDue(string Kind, string Label, string Date);

/// <summary>Reads for the logbook, always scoped to one user.</summary>
public sealed class HomeLogStore
{
    private readonly AppDbContext _db;
    public HomeLogStore(AppDbContext db) => _db = db;

    public Task<List<VehicleRow>> VehiclesAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<VehicleRow>($@"
            SELECT ""Id"", ""Name"", ""Make"", ""Model"", ""Year"", ""Plate"", ""Vin"", ""DistanceUnit"", ""RegistrationExpiry"", ""InspectionExpiry"",
                   ""InsuranceRenewal"", ""Insurer"", ""ServiceEveryMonths"", ""ServiceEveryDistance"", ""Notes"", ""CreatedAt""
            FROM ""HomeLogVehicles"" WHERE ""UserId""={userId} ORDER BY ""Id""").ToListAsync(ct);

    public async Task<VehicleRow?> VehicleAsync(string userId, int id, CancellationToken ct = default) =>
        (await _db.Database.SqlQuery<VehicleRow>($@"
            SELECT ""Id"", ""Name"", ""Make"", ""Model"", ""Year"", ""Plate"", ""Vin"", ""DistanceUnit"", ""RegistrationExpiry"", ""InspectionExpiry"",
                   ""InsuranceRenewal"", ""Insurer"", ""ServiceEveryMonths"", ""ServiceEveryDistance"", ""Notes"", ""CreatedAt""
            FROM ""HomeLogVehicles"" WHERE ""UserId""={userId} AND ""Id""={id}").ToListAsync(ct)).FirstOrDefault();

    public Task<List<ServiceRecordRow>> ServicesAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<ServiceRecordRow>($@"
            SELECT ""Id"", ""VehicleId"", ""ServiceDate"", ""Odometer"", ""WorkDone"", ""Cost"", ""Currency"", ""Garage"",
                   COALESCE(LENGTH(""ImageData""), 0) AS ""ImageLength""
            FROM ""HomeLogServices"" WHERE ""UserId""={userId} ORDER BY ""ServiceDate"" DESC, ""Id"" DESC").ToListAsync(ct);

    public Task<List<OdometerRow>> ReadingsAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<OdometerRow>($@"
            SELECT ""Id"", ""VehicleId"", ""ReadingDate"", ""Odometer""
            FROM ""HomeLogOdometer"" WHERE ""UserId""={userId} ORDER BY ""ReadingDate"" DESC, ""Id"" DESC").ToListAsync(ct);

    public Task<List<MaintenanceTaskRow>> TasksAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<MaintenanceTaskRow>($@"
            SELECT ""Id"", ""Name"", ""EveryMonths"", ""LastDone"", ""NextDue"", ""Notes""
            FROM ""HomeLogTasks"" WHERE ""UserId""={userId} ORDER BY ""NextDue"", ""Id""").ToListAsync(ct);

    /// <summary>Every odometer point for a vehicle: readings plus service records that noted one.</summary>
    internal static List<OdometerPoint> Points(int vehicleId, IEnumerable<ServiceRecordRow> services, IEnumerable<OdometerRow> readings)
    {
        var points = new List<OdometerPoint>();
        foreach (var r in readings.Where(r => r.VehicleId == vehicleId))
            if (HomeInput.ParseDate(r.ReadingDate) is { } d && r.Odometer is { } o) points.Add(new OdometerPoint(d, o));
        foreach (var s in services.Where(s => s.VehicleId == vehicleId))
            if (HomeInput.ParseDate(s.ServiceDate) is { } d && s.Odometer is { } o) points.Add(new OdometerPoint(d, o));
        return points.OrderBy(p => p.Date).ThenBy(p => p.Odometer).ToList();
    }

    /// <summary>The next service for a vehicle, from its latest service record.</summary>
    internal static NextService NextServiceFor(VehicleRow v, IEnumerable<ServiceRecordRow> services, IEnumerable<OdometerRow> readings, DateTime today)
    {
        var own = services.Where(s => s.VehicleId == v.Id && HomeInput.ParseDate(s.ServiceDate) != null)
            .OrderByDescending(s => s.ServiceDate, StringComparer.Ordinal).ThenByDescending(s => s.Id).ToList();
        var last = own.FirstOrDefault();
        // The distance limit counts from the last service's reading; without one
        // only the time limit applies.
        return HomeLogSchedule.ComputeNextService(
            HomeInput.ParseDate(last?.ServiceDate), last?.Odometer,
            v.ServiceEveryMonths, v.ServiceEveryDistance, Points(v.Id, services, readings), today);
    }

    /// <summary>Registration, inspection, insurance and service dates, soonest first.</summary>
    internal static List<VehicleDue> DueItems(VehicleRow v, NextService next)
    {
        var list = new List<VehicleDue>();
        void Add(string kind, string label, string? date) { if (HomeInput.Date(date) is { } d) list.Add(new VehicleDue(kind, label, d)); }
        Add("registration", "Registration", v.RegistrationExpiry);
        Add("inspection", "Inspection", v.InspectionExpiry);
        Add("insurance", "Insurance renewal", v.InsuranceRenewal);
        if (next.DueDate is { } sd) Add("service", "Service", HomeInput.Format(sd));
        return list.OrderBy(d => d.Date, StringComparer.Ordinal).ToList();
    }
}
