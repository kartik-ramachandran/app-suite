using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FitnessLog.Api.Data;

namespace FitnessLog.Api.Features;

/// <summary>
/// Fitness Log. Weights are kilograms and distances kilometres on the wire and
/// in storage; the page converts to the user's unit. No medical or diet advice.
/// </summary>
[ApiController]
[Authorize]
[Route("api/fitness")]
public sealed class FitnessController : ControllerBase
{
    private const int MaxEntries = 40;
    private const int MaxSets = 30;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The seeded library everyone starts with; users add their own beside it.</summary>
    public static readonly (string Name, string Kind, string Muscle)[] CommonExercises =
    [
        ("Bench press", "strength", "chest"), ("Incline dumbbell press", "strength", "chest"), ("Push-up", "strength", "chest"),
        ("Squat", "strength", "legs"), ("Front squat", "strength", "legs"), ("Leg press", "strength", "legs"), ("Lunge", "strength", "legs"),
        ("Romanian deadlift", "strength", "legs"), ("Deadlift", "strength", "back"), ("Barbell row", "strength", "back"),
        ("Pull-up", "strength", "back"), ("Lat pulldown", "strength", "back"), ("Seated cable row", "strength", "back"),
        ("Overhead press", "strength", "shoulders"), ("Lateral raise", "strength", "shoulders"),
        ("Bicep curl", "strength", "arms"), ("Tricep pushdown", "strength", "arms"), ("Dip", "strength", "arms"),
        ("Hip thrust", "strength", "glutes"), ("Calf raise", "strength", "legs"), ("Kettlebell swing", "strength", "full body"),
        ("Run", "cardio", "cardio"), ("Ride", "cardio", "cardio"), ("Walk", "cardio", "cardio"), ("Swim", "cardio", "cardio"),
        ("Rowing machine", "cardio", "cardio"), ("Elliptical", "cardio", "cardio"), ("Hike", "cardio", "cardio"),
    ];

    private readonly AppDbContext _db;
    public FitnessController(AppDbContext db) => _db = db;

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private static string Now() => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
    private IActionResult Bad(string message) => BadRequest(new { message });
    private IActionResult Missing(string what) => NotFound(new { message = $"{what} not found." });

    private static bool TryDay(string? s, out DateTime day) =>
        DateTime.TryParseExact(s?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);

    // ═══════════════════════════ Settings ═══════════════════════════

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings()
    {
        var row = (await _db.Database.SqlQuery<SettingsRow>($@"SELECT ""Unit"" FROM ""FitnessSettings"" WHERE ""UserId""={UserId}").ToListAsync()).FirstOrDefault();
        return Ok(new { unit = row?.Unit ?? "kg" });
    }

    [HttpPut("settings")]
    public async Task<IActionResult> PutSettings([FromBody] SettingsInput input)
    {
        var unit = input.Unit?.Trim().ToLowerInvariant();
        if (unit is not ("kg" or "lb")) return Bad("Unit must be kg or lb.");
        var now = Now();
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""FitnessSettings"" SET ""Unit""={unit}, ""UpdatedAt""={now} WHERE ""UserId""={UserId}");
        if (n == 0)
            await _db.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO ""FitnessSettings"" (""UserId"", ""Unit"", ""UpdatedAt"") VALUES ({UserId}, {unit}, {now})");
        return Ok(new { unit });
    }

    // ═══════════════════════════ Exercise library ═══════════════════════════

    [HttpGet("exercises")]
    public async Task<IActionResult> Exercises()
    {
        var own = await _db.Database.SqlQuery<ExerciseRow>($@"SELECT ""Id"", ""Name"", ""Kind"", ""Muscle"" FROM ""FitnessExercises"" WHERE ""UserId""={UserId} ORDER BY ""Name""").ToListAsync();
        var common = CommonExercises.Select(c => new { id = (int?)null, name = c.Name, kind = c.Kind, muscle = (string?)c.Muscle, custom = false });
        var mine = own.Select(o => new { id = (int?)o.Id, name = o.Name, kind = o.Kind, muscle = o.Muscle, custom = true });
        return Ok(mine.Concat(common));
    }

    [HttpPost("exercises")]
    public async Task<IActionResult> AddExercise([FromBody] ExerciseInput input)
    {
        var name = (input.Name ?? "").Trim();
        if (name.Length is 0 or > 80) return Bad("Give the exercise a name (up to 80 characters).");
        var kind = input.Kind == "cardio" ? "cardio" : "strength";
        var muscle = string.IsNullOrWhiteSpace(input.Muscle) ? null : input.Muscle.Trim()[..Math.Min(40, input.Muscle.Trim().Length)];
        var existing = await _db.Database.SqlQuery<ExerciseRow>($@"SELECT ""Id"", ""Name"", ""Kind"", ""Muscle"" FROM ""FitnessExercises"" WHERE ""UserId""={UserId}").ToListAsync();
        if (existing.Any(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) || CommonExercises.Any(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return Bad("That exercise is already in your library.");
        var now = Now();
        var row = (await _db.Database.SqlQuery<ExerciseRow>($@"INSERT INTO ""FitnessExercises"" (""UserId"", ""Name"", ""Kind"", ""Muscle"", ""CreatedAt"") VALUES ({UserId}, {name}, {kind}, {muscle}, {now})
            RETURNING ""Id"", ""Name"", ""Kind"", ""Muscle""").ToListAsync()).First();
        return Ok(new { id = (int?)row.Id, row.Name, row.Kind, row.Muscle, custom = true });
    }

    [HttpDelete("exercises/{id:int}")]
    public async Task<IActionResult> DeleteExercise(int id)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""FitnessExercises"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        return n == 0 ? Missing("Exercise") : Ok(new { message = "Deleted." });
    }

    // ═══════════════════════════ Workouts ═══════════════════════════

    private static (List<WorkoutEntry>? Entries, string? Error) CleanEntries(List<WorkoutEntry>? entries)
    {
        var list = entries ?? [];
        if (list.Count > MaxEntries) return (null, $"Up to {MaxEntries} exercises per workout.");
        var clean = new List<WorkoutEntry>();
        foreach (var e in list)
        {
            var name = (e.Exercise ?? "").Trim();
            if (name.Length == 0) continue;
            if (name.Length > 80) return (null, "Exercise names are limited to 80 characters.");
            var kind = e.Kind == "cardio" ? "cardio" : "strength";
            if ((e.Sets?.Count ?? 0) > MaxSets) return (null, $"Up to {MaxSets} sets per exercise.");
            var sets = (e.Sets ?? []).Where(s => s.Reps > 0 || s.WeightKg > 0).ToList();
            if (sets.Any(s => s.Reps is < 0 or > 1000 || s.WeightKg is < 0 or > 1000 || double.IsNaN(s.WeightKg)))
                return (null, "Reps must be 0–1000 and weights 0–1000 kg.");
            if (e.DistanceKm is < 0 or > 1000 || e.DurationMin is < 0 or > 1440)
                return (null, "Distance must be 0–1000 km and time 0–1440 minutes.");
            clean.Add(new WorkoutEntry
            {
                Exercise = name, Kind = kind,
                Sets = kind == "strength" ? sets.Select(s => new SetEntry { Reps = s.Reps, WeightKg = Math.Round(s.WeightKg, 2) }).ToList() : [],
                DistanceKm = kind == "cardio" ? e.DistanceKm : null,
                DurationMin = kind == "cardio" ? e.DurationMin : null,
                Notes = string.IsNullOrWhiteSpace(e.Notes) ? null : e.Notes.Trim()[..Math.Min(500, e.Notes.Trim().Length)],
            });
        }
        return (clean, null);
    }

    private (WorkoutRow? Row, string? Error) Validate(WorkoutInput input)
    {
        if (!TryDay(input.Date, out var day)) return (null, "Date must be yyyy-MM-dd.");
        var type = (input.Type ?? "").Trim().ToLowerInvariant();
        if (!WorkoutTypes.All.Contains(type)) return (null, "Unknown workout type.");
        if (input.DurationMin is < 0 or > 1440) return (null, "Duration must be 0–1440 minutes.");
        if (input.Effort is < 1 or > 10) return (null, "Effort is 1–10.");
        var (entries, error) = CleanEntries(input.Entries);
        if (entries is null) return (null, error);
        var notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim()[..Math.Min(2000, input.Notes.Trim().Length)];
        // Cardio time counts towards the session if no total was given.
        var duration = input.DurationMin ?? (entries.Sum(e => e.DurationMin ?? 0) is var m && m > 0 ? m : null);
        return (new WorkoutRow { Date = day.ToString("yyyy-MM-dd"), Type = type, DurationMin = duration, Effort = input.Effort, Notes = notes, EntriesJson = JsonSerializer.Serialize(entries, Json) }, null);
    }

    private static object View(WorkoutRow r) => new
    {
        r.Id, r.Date, r.Type, r.DurationMin, r.Effort, r.Notes, r.CreatedAt, r.UpdatedAt,
        entries = (JsonSerializer.Deserialize<List<WorkoutEntry>>(r.EntriesJson, Json) ?? []).Select(e => new
        {
            e.Exercise, e.Kind, e.Sets, e.DistanceKm, e.DurationMin, e.Notes,
            paceMinPerKm = FitnessMath.Pace(e.DistanceKm, e.DurationMin) is { } p ? Math.Round(p, 2) : (double?)null,
            volumeKg = FitnessMath.Volume(e),
            e1rmKg = FitnessMath.BestSet(e) is { } b ? Math.Round(FitnessMath.Epley(b.WeightKg, b.Reps), 1) : (double?)null,
        }),
    };

    private async Task<List<WorkoutRow>> AllWorkouts(string? from = null, string? to = null) =>
        await _db.Database.SqlQuery<WorkoutRow>($@"SELECT ""Id"", ""Date"", ""Type"", ""DurationMin"", ""Effort"", ""Notes"", ""EntriesJson"", ""CreatedAt"", ""UpdatedAt""
            FROM ""FitnessWorkouts"" WHERE ""UserId""={UserId} AND ""Date"" >= {from ?? "0000-00-00"} AND ""Date"" <= {to ?? "9999-99-99"}
            ORDER BY ""Date"" DESC, ""Id"" DESC LIMIT 2000").ToListAsync();

    private async Task<WorkoutRow?> FindWorkout(int id) =>
        (await _db.Database.SqlQuery<WorkoutRow>($@"SELECT ""Id"", ""Date"", ""Type"", ""DurationMin"", ""Effort"", ""Notes"", ""EntriesJson"", ""CreatedAt"", ""UpdatedAt""
            FROM ""FitnessWorkouts"" WHERE ""Id""={id} AND ""UserId""={UserId}").ToListAsync()).FirstOrDefault();

    [HttpGet("workouts")]
    public async Task<IActionResult> ListWorkouts([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int take = 200)
    {
        if (from != null && !TryDay(from, out _)) return Bad("from must be yyyy-MM-dd.");
        if (to != null && !TryDay(to, out _)) return Bad("to must be yyyy-MM-dd.");
        return Ok((await AllWorkouts(from, to)).Take(Math.Clamp(take, 1, 2000)).Select(View));
    }

    [HttpGet("workouts/{id:int}")]
    public async Task<IActionResult> GetWorkout(int id) => await FindWorkout(id) is { } w ? Ok(View(w)) : Missing("Workout");

    [HttpPost("workouts")]
    public async Task<IActionResult> CreateWorkout([FromBody] WorkoutInput input)
    {
        var (w, error) = Validate(input);
        if (w is null) return Bad(error!);
        var now = Now();
        var row = (await _db.Database.SqlQuery<WorkoutRow>($@"INSERT INTO ""FitnessWorkouts"" (""UserId"", ""Date"", ""Type"", ""DurationMin"", ""Effort"", ""Notes"", ""EntriesJson"", ""CreatedAt"", ""UpdatedAt"")
            VALUES ({UserId}, {w.Date}, {w.Type}, {w.DurationMin}, {w.Effort}, {w.Notes}, {w.EntriesJson}, {now}, {now})
            RETURNING ""Id"", ""Date"", ""Type"", ""DurationMin"", ""Effort"", ""Notes"", ""EntriesJson"", ""CreatedAt"", ""UpdatedAt""").ToListAsync()).First();
        return Ok(View(row));
    }

    [HttpPut("workouts/{id:int}")]
    public async Task<IActionResult> UpdateWorkout(int id, [FromBody] WorkoutInput input)
    {
        var (w, error) = Validate(input);
        if (w is null) return Bad(error!);
        var now = Now();
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""FitnessWorkouts"" SET ""Date""={w.Date}, ""Type""={w.Type}, ""DurationMin""={w.DurationMin}, ""Effort""={w.Effort},
            ""Notes""={w.Notes}, ""EntriesJson""={w.EntriesJson}, ""UpdatedAt""={now} WHERE ""Id""={id} AND ""UserId""={UserId}");
        return n == 0 ? Missing("Workout") : Ok(View((await FindWorkout(id))!));
    }

    [HttpDelete("workouts/{id:int}")]
    public async Task<IActionResult> DeleteWorkout(int id)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""FitnessWorkouts"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        return n == 0 ? Missing("Workout") : Ok(new { message = "Deleted." });
    }

    /// <summary>"Repeat last workout": a copy of the most recent one, dated today (or the given date).</summary>
    [HttpPost("workouts/repeat-last")]
    public async Task<IActionResult> RepeatLast([FromQuery] string? date)
    {
        var last = (await AllWorkouts()).FirstOrDefault();
        if (last is null) return Missing("A previous workout");
        var day = date != null && TryDay(date, out var d) ? d.ToString("yyyy-MM-dd") : DateTime.UtcNow.ToString("yyyy-MM-dd");
        return await CreateWorkout(new WorkoutInput
        {
            Date = day, Type = last.Type, DurationMin = last.DurationMin, Effort = null, Notes = null,
            Entries = JsonSerializer.Deserialize<List<WorkoutEntry>>(last.EntriesJson, Json),
        });
    }

    // ═══════════════════════════ Routines ═══════════════════════════

    private static object View(RoutineRow r) => new { r.Id, r.Name, r.Type, r.CreatedAt, entries = JsonSerializer.Deserialize<List<WorkoutEntry>>(r.EntriesJson, Json) ?? [] };

    [HttpGet("routines")]
    public async Task<IActionResult> Routines() =>
        Ok((await _db.Database.SqlQuery<RoutineRow>($@"SELECT ""Id"", ""Name"", ""Type"", ""EntriesJson"", ""CreatedAt"" FROM ""FitnessRoutines"" WHERE ""UserId""={UserId} ORDER BY ""Name""").ToListAsync()).Select(View));

    [HttpPost("routines")]
    public async Task<IActionResult> CreateRoutine([FromBody] RoutineInput input)
    {
        var name = (input.Name ?? "").Trim();
        if (name.Length is 0 or > 80) return Bad("Give the routine a name (up to 80 characters).");
        var type = (input.Type ?? "strength").Trim().ToLowerInvariant();
        if (!WorkoutTypes.All.Contains(type)) return Bad("Unknown workout type.");
        var (entries, error) = CleanEntries(input.Entries);
        if (entries is null) return Bad(error!);
        if (entries.Count == 0) return Bad("Add at least one exercise to the routine.");
        var json = JsonSerializer.Serialize(entries, Json);
        var now = Now();
        var row = (await _db.Database.SqlQuery<RoutineRow>($@"INSERT INTO ""FitnessRoutines"" (""UserId"", ""Name"", ""Type"", ""EntriesJson"", ""CreatedAt"") VALUES ({UserId}, {name}, {type}, {json}, {now})
            RETURNING ""Id"", ""Name"", ""Type"", ""EntriesJson"", ""CreatedAt""").ToListAsync()).First();
        return Ok(View(row));
    }

    [HttpDelete("routines/{id:int}")]
    public async Task<IActionResult> DeleteRoutine(int id)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""FitnessRoutines"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        return n == 0 ? Missing("Routine") : Ok(new { message = "Deleted." });
    }

    // ═══════════════════════════ Progress ═══════════════════════════

    private async Task<ProgressReport> Report() =>
        FitnessMath.Analyse((await AllWorkouts()).Select(r => new Workout(r.Id, FitnessMath.Day(r.Date), r.Type, r.DurationMin ?? 0,
            JsonSerializer.Deserialize<List<WorkoutEntry>>(r.EntriesJson, Json) ?? [])));

    [HttpGet("progress")]
    public async Task<IActionResult> Progress() => Ok(await Report());

    [HttpGet("summary")]
    public async Task<IActionResult> Summary([FromQuery] string? date)
    {
        var day = date != null && TryDay(date, out var d) ? d : DateTime.UtcNow.Date;
        return Ok(FitnessMath.WeekSummary(await Report(), day));
    }

    // ═══════════════════════════ Body weight ═══════════════════════════

    [HttpGet("body-weight")]
    public async Task<IActionResult> BodyWeights()
    {
        var rows = await _db.Database.SqlQuery<BodyWeightRow>($@"SELECT ""Id"", ""Date"", ""WeightKg"" FROM ""FitnessBodyWeights"" WHERE ""UserId""={UserId} ORDER BY ""Date"", ""Id"" LIMIT 2000").ToListAsync();
        return Ok(FitnessMath.Trend(rows).Select(x => new { x.Row.Id, x.Row.Date, x.Row.WeightKg, trendKg = x.Trend }));
    }

    [HttpPost("body-weight")]
    public async Task<IActionResult> AddBodyWeight([FromBody] BodyWeightInput input)
    {
        if (!TryDay(input.Date, out var day)) return Bad("Date must be yyyy-MM-dd.");
        if (input.WeightKg is not (>= 20 and <= 400)) return Bad("Weight must be between 20 and 400 kg.");
        var date = day.ToString("yyyy-MM-dd");
        var kg = Math.Round(input.WeightKg.Value, 2);
        var now = Now();
        var row = (await _db.Database.SqlQuery<BodyWeightRow>($@"INSERT INTO ""FitnessBodyWeights"" (""UserId"", ""Date"", ""WeightKg"", ""CreatedAt"") VALUES ({UserId}, {date}, {kg}, {now})
            RETURNING ""Id"", ""Date"", ""WeightKg""").ToListAsync()).First();
        return Ok(row);
    }

    [HttpDelete("body-weight/{id:int}")]
    public async Task<IActionResult> DeleteBodyWeight(int id)
    {
        var n = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""FitnessBodyWeights"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        return n == 0 ? Missing("Weigh-in") : Ok(new { message = "Deleted." });
    }

    // ═══════════════════════════ Food (read-only, from Kitchen) ═══════════════════════════

    /// <summary>Daily intake from Kitchen Manager's meal log beside each day's training. Read-only: meals are logged in Kitchen Manager.</summary>
    [HttpGet("food")]
    public async Task<IActionResult> Food([FromServices] KitchenMeals kitchen, [FromQuery] int days = 14, [FromQuery] string? today = null)
    {
        days = Math.Clamp(days, 1, 90);
        // The user's today (ahead of or behind UTC by up to a day), so this morning's breakfast is on today's row.
        var to = TryDay(today, out var t) && Math.Abs((t - DateTime.UtcNow.Date).TotalDays) <= 1 ? t : DateTime.UtcNow.Date;
        var from = to.AddDays(-(days - 1));
        var fromText = from.ToString("yyyy-MM-dd");
        var toText = to.ToString("yyyy-MM-dd");
        var email = (await _db.Users.Where(u => u.Id == UserId).Select(u => u.Email).FirstOrDefaultAsync()) ?? "";
        var food = kitchen.Read(email, from, to);
        var meals = food.Meals;
        var workouts = await AllWorkouts(fromText, toText);
        var list = Enumerable.Range(0, days).Select(i => from.AddDays(i).ToString("yyyy-MM-dd")).Reverse().Select(d =>
        {
            var m = meals.Where(x => (x.LoggedDate ?? "").StartsWith(d, StringComparison.Ordinal)).ToList();
            var w = workouts.Where(x => x.Date == d).ToList();
            return new
            {
                date = d, meals = m.Count,
                calories = Math.Round(m.Sum(x => x.Calories ?? 0)), protein = Math.Round(m.Sum(x => x.Protein ?? 0), 1),
                carbs = Math.Round(m.Sum(x => x.Carbs ?? 0), 1), fat = Math.Round(m.Sum(x => x.Fat ?? 0), 1),
                sessions = w.Count, minutes = Math.Round(w.Sum(x => x.DurationMin ?? 0)),
            };
        }).ToList();
        return Ok(new { connected = food.Connected, note = food.Note, days = list });
    }
}
