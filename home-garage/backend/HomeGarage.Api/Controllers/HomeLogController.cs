using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using HomeGarage.Api.Data;
using HomeGarage.Api.Services;

using HomeGarage.Api.Features;

namespace HomeGarage.Api.Controllers;

/// <summary>
/// Home &amp; Garage: vehicles (renewals, odometer, service history) and repeating
/// home maintenance. A photographed document only prefills a form; the user
/// saves through the normal endpoints.
/// </summary>
[Authorize]
[ApiController]
[Route("api/home-log")]
public sealed class HomeLogController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly HomeLogStore _store;
    private readonly AzureVisionService _vision;
    private readonly HomeLogUpcoming _upcoming;
    private readonly ILogger<HomeLogController> _logger;
    private const int PhotoRequestLimit = 4_500_000;

    public HomeLogController(AppDbContext db, HomeLogStore store, AzureVisionService vision, HomeLogUpcoming upcoming, ILogger<HomeLogController> logger)
    { _db = db; _store = store; _vision = vision; _upcoming = upcoming; _logger = logger; }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private static DateTime Today => DateTime.UtcNow.Date;
    private static string Now => DateTime.UtcNow.ToString("o");

    /// <summary>Suggested home maintenance jobs, added with one click.</summary>
    public static readonly (string Name, int EveryMonths, string Notes)[] Suggestions =
    [
        ("Test smoke alarms", 1, "Press the test button on each alarm; replace batteries yearly."),
        ("Clean gutters", 6, "Clear leaves before winter and after autumn."),
        ("Clean heat pump filters", 3, "Vacuum or rinse the indoor unit's filters."),
        ("Check water heater", 12, "Look for leaks and test the pressure relief valve."),
        ("Flush drains and traps", 6, ""),
        ("Service the heating or air conditioning", 12, ""),
    ];

    // ── Vehicles ────────────────────────────────────────────────────────────

    [HttpGet("vehicles")]
    public async Task<IActionResult> Vehicles()
    {
        var vehicles = await _store.VehiclesAsync(UserId);
        var services = await _store.ServicesAsync(UserId);
        var readings = await _store.ReadingsAsync(UserId);
        return Ok(vehicles.Select(v => View(v, services, readings)));
    }

    [HttpGet("vehicles/{id:int}")]
    public async Task<IActionResult> Vehicle(int id)
    {
        var v = await _store.VehicleAsync(UserId, id);
        if (v == null) return NotFound(new { message = "Vehicle not found." });
        var services = await _store.ServicesAsync(UserId);
        var readings = await _store.ReadingsAsync(UserId);
        return Ok(new
        {
            vehicle = View(v, services, readings),
            services = services.Where(s => s.VehicleId == id).Select(ServiceView),
            readings = readings.Where(r => r.VehicleId == id),
        });
    }

    [HttpPost("vehicles")]
    public async Task<IActionResult> CreateVehicle([FromBody] VehicleRequest req)
    {
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var count = (await _db.Database.SqlQuery<CountRow>($@"SELECT CAST(COUNT(*) AS INTEGER) AS ""Value"" FROM ""HomeLogVehicles"" WHERE ""UserId""={UserId}").ToListAsync()).First().Value;
        if (count >= 50) return BadRequest(new { message = "That's the most vehicles one account can hold." });
        var now = Now;
        var unit = Unit(req.DistanceUnit);
        var id = (await _db.Database.SqlQuery<IdRow>($@"
            INSERT INTO ""HomeLogVehicles"" (""UserId"", ""Name"", ""Make"", ""Model"", ""Year"", ""Plate"", ""Vin"", ""DistanceUnit"", ""RegistrationExpiry"",
                ""InspectionExpiry"", ""InsuranceRenewal"", ""Insurer"", ""ServiceEveryMonths"", ""ServiceEveryDistance"", ""Notes"", ""CreatedAt"", ""UpdatedAt"")
            VALUES ({UserId}, {HomeInput.Text(req.Name, 80)}, {HomeInput.Text(req.Make, 60)}, {HomeInput.Text(req.Model, 60)}, {HomeInput.Whole(req.Year, 1900, 2100)},
                {HomeInput.Text(req.Plate, 20)?.ToUpperInvariant()}, {HomeInput.Text(req.Vin, 30)?.ToUpperInvariant()}, {unit}, {HomeInput.Date(req.RegistrationExpiry)},
                {HomeInput.Date(req.InspectionExpiry)}, {HomeInput.Date(req.InsuranceRenewal)}, {HomeInput.Text(req.Insurer, 100)},
                {HomeInput.Whole(req.ServiceEveryMonths, 1, 120)}, {HomeInput.Whole(req.ServiceEveryDistance, 1, 1_000_000)}, {HomeInput.Text(req.Notes, 2000)}, {now}, {now})
            RETURNING ""Id""").ToListAsync()).First().Id;

        if (HomeInput.Whole(req.Odometer, 0, 10_000_000) is { } odo)
            await AddReading(id, HomeInput.Format(Today), odo);
        await _upcoming.VehicleChangedAsync(UserId, id);
        return await Vehicle(id);
    }

    [HttpPut("vehicles/{id:int}")]
    public async Task<IActionResult> UpdateVehicle(int id, [FromBody] VehicleRequest req)
    {
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""HomeLogVehicles"" SET ""Name""={HomeInput.Text(req.Name, 80)}, ""Make""={HomeInput.Text(req.Make, 60)}, ""Model""={HomeInput.Text(req.Model, 60)},
                ""Year""={HomeInput.Whole(req.Year, 1900, 2100)}, ""Plate""={HomeInput.Text(req.Plate, 20)?.ToUpperInvariant()}, ""Vin""={HomeInput.Text(req.Vin, 30)?.ToUpperInvariant()},
                ""DistanceUnit""={Unit(req.DistanceUnit)}, ""RegistrationExpiry""={HomeInput.Date(req.RegistrationExpiry)}, ""InspectionExpiry""={HomeInput.Date(req.InspectionExpiry)},
                ""InsuranceRenewal""={HomeInput.Date(req.InsuranceRenewal)}, ""Insurer""={HomeInput.Text(req.Insurer, 100)},
                ""ServiceEveryMonths""={HomeInput.Whole(req.ServiceEveryMonths, 1, 120)}, ""ServiceEveryDistance""={HomeInput.Whole(req.ServiceEveryDistance, 1, 1_000_000)},
                ""Notes""={HomeInput.Text(req.Notes, 2000)}, ""UpdatedAt""={Now}
            WHERE ""Id""={id} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Vehicle not found." });
        await _upcoming.VehicleChangedAsync(UserId, id);
        return await Vehicle(id);
    }

    [HttpDelete("vehicles/{id:int}")]
    public async Task<IActionResult> DeleteVehicle(int id)
    {
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""HomeLogVehicles"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Vehicle not found." });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""HomeLogServices"" WHERE ""VehicleId""={id} AND ""UserId""={UserId}");
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""HomeLogOdometer"" WHERE ""VehicleId""={id} AND ""UserId""={UserId}");
        await _upcoming.VehicleChangedAsync(UserId, id);
        return Ok(new { message = "Vehicle removed." });
    }

    // ── Odometer ────────────────────────────────────────────────────────────

    [HttpPost("vehicles/{id:int}/odometer")]
    public async Task<IActionResult> AddOdometer(int id, [FromBody] OdometerRequest req)
    {
        if (await _store.VehicleAsync(UserId, id) == null) return NotFound(new { message = "Vehicle not found." });
        if (HomeInput.Whole(req.Odometer, 0, 10_000_000) is not { } odo) return BadRequest(new { message = "Enter the odometer reading." });
        if (HomeInput.IsBadDate(req.ReadingDate)) return BadRequest(new { message = "Use a valid date." });
        await AddReading(id, HomeInput.Date(req.ReadingDate) ?? HomeInput.Format(Today), odo);
        await _upcoming.VehicleChangedAsync(UserId, id);
        return await Vehicle(id);
    }

    [HttpDelete("odometer/{id:int}")]
    public async Task<IActionResult> DeleteOdometer(int id)
    {
        var reading = (await _store.ReadingsAsync(UserId)).FirstOrDefault(r => r.Id == id);
        if (reading == null) return NotFound(new { message = "Reading not found." });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""HomeLogOdometer"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        await _upcoming.VehicleChangedAsync(UserId, reading.VehicleId);
        return Ok(new { message = "Reading removed." });
    }

    private Task<int> AddReading(int vehicleId, string date, int odometer) => _db.Database.ExecuteSqlInterpolatedAsync($@"
        INSERT INTO ""HomeLogOdometer"" (""UserId"", ""VehicleId"", ""ReadingDate"", ""Odometer"", ""CreatedAt"")
        VALUES ({UserId}, {vehicleId}, {date}, {odometer}, {Now})");

    // ── Service records ─────────────────────────────────────────────────────

    [HttpPost("vehicles/{id:int}/services")]
    [RequestSizeLimit(PhotoRequestLimit)]
    public async Task<IActionResult> AddService(int id, [FromBody] ServiceRequest req)
    {
        if (await _store.VehicleAsync(UserId, id) == null) return NotFound(new { message = "Vehicle not found." });
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var image = HomeInput.IsDataImage(req.ImageData) ? req.ImageData : null;
        var newId = (await _db.Database.SqlQuery<IdRow>($@"
            INSERT INTO ""HomeLogServices"" (""UserId"", ""VehicleId"", ""ServiceDate"", ""Odometer"", ""WorkDone"", ""Cost"", ""Currency"", ""Garage"", ""ImageData"", ""CreatedAt"")
            VALUES ({UserId}, {id}, {HomeInput.Date(req.ServiceDate)}, {HomeInput.Whole(req.Odometer, 0, 10_000_000)}, {HomeInput.Text(req.WorkDone, 2000)},
                {HomeInput.Money(req.Cost)}, {HomeInput.Currency(req.Currency)}, {HomeInput.Text(req.Garage, 120)}, {image}, {Now})
            RETURNING ""Id""").ToListAsync()).First().Id;
        await _upcoming.VehicleChangedAsync(UserId, id);
        return Ok(await ServiceById(newId));
    }

    [HttpPut("services/{id:int}")]
    [RequestSizeLimit(PhotoRequestLimit)]
    public async Task<IActionResult> UpdateService(int id, [FromBody] ServiceRequest req)
    {
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""HomeLogServices"" SET ""ServiceDate""={HomeInput.Date(req.ServiceDate)}, ""Odometer""={HomeInput.Whole(req.Odometer, 0, 10_000_000)},
                ""WorkDone""={HomeInput.Text(req.WorkDone, 2000)}, ""Cost""={HomeInput.Money(req.Cost)}, ""Currency""={HomeInput.Currency(req.Currency)},
                ""Garage""={HomeInput.Text(req.Garage, 120)}
            WHERE ""Id""={id} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Service record not found." });
        if (HomeInput.IsDataImage(req.ImageData))
            await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""HomeLogServices"" SET ""ImageData""={req.ImageData} WHERE ""Id""={id} AND ""UserId""={UserId}");
        else if (req.RemoveImage)
            await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""HomeLogServices"" SET ""ImageData""=NULL WHERE ""Id""={id} AND ""UserId""={UserId}");
        if ((await _store.ServicesAsync(UserId)).FirstOrDefault(s => s.Id == id) is { } saved)
            await _upcoming.VehicleChangedAsync(UserId, saved.VehicleId);
        return Ok(await ServiceById(id));
    }

    [HttpDelete("services/{id:int}")]
    public async Task<IActionResult> DeleteService(int id)
    {
        var record = (await _store.ServicesAsync(UserId)).FirstOrDefault(s => s.Id == id);
        if (record == null) return NotFound(new { message = "Service record not found." });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""HomeLogServices"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        await _upcoming.VehicleChangedAsync(UserId, record.VehicleId);
        return Ok(new { message = "Service record removed." });
    }

    /// <summary>The receipt photo of one of the signed-in user's service records.</summary>
    [HttpGet("services/{id:int}/image")]
    public async Task<IActionResult> ServiceImage(int id)
    {
        var data = (await _db.Database.SqlQuery<ImageRow>($@"SELECT ""ImageData"" FROM ""HomeLogServices"" WHERE ""Id""={id} AND ""UserId""={UserId}").ToListAsync()).FirstOrDefault();
        return StoredImages.Serve(this, "service", id, data?.ImageData);
    }

    private async Task<object?> ServiceById(int id)
    {
        var row = (await _store.ServicesAsync(UserId)).FirstOrDefault(s => s.Id == id);
        return row == null ? null : ServiceView(row);
    }

    // ── Home maintenance ────────────────────────────────────────────────────

    [HttpGet("tasks")]
    public async Task<IActionResult> Tasks()
    {
        var tasks = await _store.TasksAsync(UserId);
        var done = await _db.Database.SqlQuery<TaskDoneRow>($@"
            SELECT ""Id"", ""TaskId"", ""DoneOn"", ""Notes"" FROM ""HomeLogTaskDone"" WHERE ""UserId""={UserId} ORDER BY ""DoneOn"" DESC, ""Id"" DESC").ToListAsync();
        var today = Today;
        // Overdue and soonest first; tasks with no date at the end.
        return Ok(tasks.OrderBy(t => t.NextDue == null).ThenBy(t => t.NextDue, StringComparer.Ordinal).Select(t => new
        {
            t.Id, t.Name, t.EveryMonths, t.LastDone, t.NextDue, t.Notes,
            daysAway = HomeInput.ParseDate(t.NextDue) is { } d ? (int?)(d - today).Days : null,
            overdue = HomeInput.ParseDate(t.NextDue) is { } d2 && d2 < today,
            history = done.Where(h => h.TaskId == t.Id).Take(5),
        }));
    }

    [HttpGet("tasks/suggestions")]
    public async Task<IActionResult> TaskSuggestions()
    {
        var have = (await _store.TasksAsync(UserId)).Select(t => t.Name ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Ok(Suggestions.Where(s => !have.Contains(s.Name)).Select(s => new { name = s.Name, everyMonths = s.EveryMonths, notes = s.Notes }));
    }

    [HttpPost("tasks")]
    public async Task<IActionResult> CreateTask([FromBody] TaskRequest req)
    {
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var count = (await _db.Database.SqlQuery<CountRow>($@"SELECT CAST(COUNT(*) AS INTEGER) AS ""Value"" FROM ""HomeLogTasks"" WHERE ""UserId""={UserId}").ToListAsync()).First().Value;
        if (count >= 200) return BadRequest(new { message = "That's the most tasks one account can hold." });
        var (last, next) = Dates(req);
        var now = Now;
        var id = (await _db.Database.SqlQuery<IdRow>($@"
            INSERT INTO ""HomeLogTasks"" (""UserId"", ""Name"", ""EveryMonths"", ""LastDone"", ""NextDue"", ""Notes"", ""CreatedAt"", ""UpdatedAt"")
            VALUES ({UserId}, {HomeInput.Text(req.Name, 120)}, {HomeInput.Whole(req.EveryMonths, 1, 120)}, {last}, {next}, {HomeInput.Text(req.Notes, 2000)}, {now}, {now})
            RETURNING ""Id""").ToListAsync()).First().Id;
        await _upcoming.TaskChangedAsync(UserId, id);
        return Ok(await TaskById(id));
    }

    [HttpPut("tasks/{id:int}")]
    public async Task<IActionResult> UpdateTask(int id, [FromBody] TaskRequest req)
    {
        if (Validate(req) is { } bad) return BadRequest(new { message = bad });
        var (last, next) = Dates(req);
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""HomeLogTasks"" SET ""Name""={HomeInput.Text(req.Name, 120)}, ""EveryMonths""={HomeInput.Whole(req.EveryMonths, 1, 120)},
                ""LastDone""={last}, ""NextDue""={next}, ""Notes""={HomeInput.Text(req.Notes, 2000)}, ""UpdatedAt""={Now}
            WHERE ""Id""={id} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Task not found." });
        await _upcoming.TaskChangedAsync(UserId, id);
        return Ok(await TaskById(id));
    }

    /// <summary>Log that the job was done and roll the next due date on from that day.</summary>
    [HttpPost("tasks/{id:int}/done")]
    public async Task<IActionResult> TaskDone(int id, [FromBody] TaskDoneRequest? req)
    {
        var task = (await _store.TasksAsync(UserId)).FirstOrDefault(t => t.Id == id);
        if (task == null) return NotFound(new { message = "Task not found." });
        if (HomeInput.IsBadDate(req?.DoneOn)) return BadRequest(new { message = "Use a valid date." });
        var doneOn = HomeInput.ParseDate(req?.DoneOn) ?? Today;
        if (doneOn > Today.AddDays(1)) return BadRequest(new { message = "That date is in the future." });
        var next = HomeLogSchedule.NextDue(doneOn, task.EveryMonths);
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO ""HomeLogTaskDone"" (""UserId"", ""TaskId"", ""DoneOn"", ""Notes"", ""CreatedAt"")
            VALUES ({UserId}, {id}, {HomeInput.Format(doneOn)}, {HomeInput.Text(req?.Notes, 500)}, {Now})");
        // An older completion logged late must not move the dates backwards.
        if (HomeInput.ParseDate(task.LastDone) is not { } prev || doneOn >= prev)
            await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE ""HomeLogTasks"" SET ""LastDone""={HomeInput.Format(doneOn)}, ""NextDue""={(next is { } n ? HomeInput.Format(n) : null)}, ""UpdatedAt""={Now}
                WHERE ""Id""={id} AND ""UserId""={UserId}");
        await _upcoming.TaskChangedAsync(UserId, id);
        return Ok(await TaskById(id));
    }

    [HttpDelete("tasks/{id:int}")]
    public async Task<IActionResult> DeleteTask(int id)
    {
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""HomeLogTasks"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Task not found." });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""HomeLogTaskDone"" WHERE ""TaskId""={id} AND ""UserId""={UserId}");
        await _upcoming.TaskChangedAsync(UserId, id);
        return Ok(new { message = "Task removed." });
    }

    private async Task<MaintenanceTaskRow?> TaskById(int id) => (await _store.TasksAsync(UserId)).FirstOrDefault(t => t.Id == id);

    /// <summary>Last done as given; next due as given, else rolled on from last done, else today.</summary>
    private static (string? Last, string? Next) Dates(TaskRequest req)
    {
        var last = HomeInput.ParseDate(req.LastDone);
        var next = HomeInput.ParseDate(req.NextDue) ?? HomeLogSchedule.NextDue(last, HomeInput.Whole(req.EveryMonths, 1, 120), Today);
        return (last is { } l ? HomeInput.Format(l) : null, next is { } n ? HomeInput.Format(n) : null);
    }

    // ── Snap a document ─────────────────────────────────────────────────────

    /// <summary>Read a registration, inspection, insurance or service document into suggested values. Saves nothing.</summary>
    [HttpPost("scan")]
    [EnableRateLimiting("ai-generation")]
    [RequestSizeLimit(PhotoRequestLimit)]
    public Task<IActionResult> Scan([FromBody] ImageRequest req) =>
        HomeVision.RunAsync(this, _vision, _logger, req.ImageData, HomeLogScan.Prompt(HomeInput.Format(Today)),
            "Read this vehicle document.", HomeLogScan.Parse);

    // ── Shapes ──────────────────────────────────────────────────────────────

    private object View(VehicleRow v, List<ServiceRecordRow> services, List<OdometerRow> readings)
    {
        var next = HomeLogStore.NextServiceFor(v, services, readings, Today);
        var due = HomeLogStore.DueItems(v, next);
        var points = HomeLogStore.Points(v.Id, services, readings);
        var lastService = services.Where(s => s.VehicleId == v.Id).OrderByDescending(s => s.ServiceDate, StringComparer.Ordinal).FirstOrDefault();
        return new
        {
            v.Id, v.Name, v.Make, v.Model, v.Year, v.Plate, v.Vin, distanceUnit = v.DistanceUnit ?? "km",
            v.RegistrationExpiry, v.InspectionExpiry, v.InsuranceRenewal, v.Insurer, v.ServiceEveryMonths, v.ServiceEveryDistance, v.Notes,
            latestOdometer = points.Count > 0 ? points.Max(p => p.Odometer) : (int?)null,
            lastServiceDate = lastService?.ServiceDate,
            nextService = new
            {
                dueDate = next.DueDate is { } d ? HomeInput.Format(d) : null,
                next.DueOdometer, next.By, estimated = next.DistanceDateEstimated,
            },
            dueItems = due.Select(x => new { x.Kind, x.Label, x.Date, daysAway = (HomeInput.ParseDate(x.Date)!.Value - Today).Days }),
        };
    }

    private static object ServiceView(ServiceRecordRow s) => new
    {
        s.Id, s.VehicleId, s.ServiceDate, s.Odometer, s.WorkDone, s.Cost, s.Currency, s.Garage,
        imageUrl = StoredImages.Url($"/home-log/services/{s.Id}/image", s.ImageLength),
    };

    private static string Unit(string? u) => string.Equals(u?.Trim(), "mi", StringComparison.OrdinalIgnoreCase) ? "mi" : "km";

    private static string? Validate(VehicleRequest r)
    {
        if (HomeInput.Text(r.Name, 80) == null && HomeInput.Text(r.Make, 60) == null && HomeInput.Text(r.Model, 60) == null)
            return "Give the vehicle a name, or its make and model.";
        if (HomeInput.IsBadDate(r.RegistrationExpiry) || HomeInput.IsBadDate(r.InspectionExpiry) || HomeInput.IsBadDate(r.InsuranceRenewal))
            return "Use valid dates (yyyy-MM-dd).";
        if (r.Year != null && HomeInput.Whole(r.Year, 1900, 2100) == null) return "Enter a year between 1900 and 2100.";
        if (r.ServiceEveryMonths != null && HomeInput.Whole(r.ServiceEveryMonths, 1, 120) == null) return "Service interval months must be between 1 and 120.";
        if (r.ServiceEveryDistance != null && HomeInput.Whole(r.ServiceEveryDistance, 1, 1_000_000) == null) return "Service interval distance must be between 1 and 1,000,000.";
        if (r.Notes is { Length: > 2000 }) return "Notes are limited to 2,000 characters.";
        return null;
    }

    private static string? Validate(ServiceRequest r)
    {
        if (HomeInput.ParseDate(r.ServiceDate) == null) return "Enter the service date.";
        if (r.Odometer != null && HomeInput.Whole(r.Odometer, 0, 10_000_000) == null) return "Enter a valid odometer reading.";
        if (r.Cost != null && HomeInput.Money(r.Cost) == null) return "Enter a valid cost.";
        if (r.ImageData is { Length: > HomeInput.MaxImageChars }) return "That photo is too large.";
        if (r.ImageData is { Length: > 0 } && !HomeInput.IsDataImage(r.ImageData)) return "That photo couldn't be read.";
        return null;
    }

    private static string? Validate(TaskRequest r)
    {
        if (HomeInput.Text(r.Name, 120) == null) return "Name the task.";
        if (r.EveryMonths != null && HomeInput.Whole(r.EveryMonths, 1, 120) == null) return "Repeat every 1 to 120 months.";
        if (HomeInput.IsBadDate(r.LastDone) || HomeInput.IsBadDate(r.NextDue)) return "Use valid dates (yyyy-MM-dd).";
        return null;
    }

    public sealed class IdRow { public int Id { get; set; } }
    public sealed class ImageRow { public string? ImageData { get; set; } }
    public sealed class CountRow { public int Value { get; set; } }
}

public sealed class VehicleRequest
{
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
    /// <summary>On create only: the current reading, logged for today.</summary>
    public int? Odometer { get; set; }
}

public sealed class OdometerRequest
{
    public string? ReadingDate { get; set; }
    public int? Odometer { get; set; }
}

public sealed class ServiceRequest
{
    public string? ServiceDate { get; set; }
    public int? Odometer { get; set; }
    public string? WorkDone { get; set; }
    public double? Cost { get; set; }
    public string? Currency { get; set; }
    public string? Garage { get; set; }
    public string? ImageData { get; set; }
    public bool RemoveImage { get; set; }
}

public sealed class TaskRequest
{
    public string? Name { get; set; }
    public int? EveryMonths { get; set; }
    public string? LastDone { get; set; }
    public string? NextDue { get; set; }
    public string? Notes { get; set; }
}

public sealed class TaskDoneRequest
{
    public string? DoneOn { get; set; }
    public string? Notes { get; set; }
}

public sealed class ImageRequest
{
    public string? ImageData { get; set; }
}
