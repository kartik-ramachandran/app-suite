using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using FitnessLog.Api.Features;
using static FitnessLog.Api.Tests.Http;

namespace FitnessLog.Api.Tests;

public class FitnessMathTests
{
    private static WorkoutEntry Lift(string name, params (int Reps, double Kg)[] sets) =>
        new() { Exercise = name, Kind = "strength", Sets = sets.Select(s => new SetEntry { Reps = s.Reps, WeightKg = s.Kg }).ToList() };

    private static WorkoutEntry Cardio(string name, double km, double min) => new() { Exercise = name, Kind = "cardio", DistanceKm = km, DurationMin = min };

    private static Workout W(int id, string date, double minutes, params WorkoutEntry[] entries) => new(id, FitnessMath.Day(date), "strength", minutes, entries);

    [Fact]
    public void Epley_and_pace()
    {
        Assert.Equal(100, FitnessMath.Epley(100, 1));
        Assert.Equal(133.33, FitnessMath.Epley(100, 10), 2);
        Assert.Equal(116.67, FitnessMath.Epley(100, 5), 2);
        Assert.Equal(0, FitnessMath.Epley(100, 0));
        Assert.Equal(0, FitnessMath.Epley(0, 5));
        Assert.Equal(5.5, FitnessMath.Pace(5, 27.5));
        Assert.Null(FitnessMath.Pace(0, 30));
        Assert.Null(FitnessMath.Pace(5, null));
    }

    [Fact]
    public void Volume_and_best_set()
    {
        var squat = Lift("Squat", (5, 100), (5, 100), (3, 110), (0, 50));
        Assert.Equal(5 * 100 + 5 * 100 + 3 * 110, FitnessMath.Volume(squat));
        var best = FitnessMath.BestSet(squat)!;
        Assert.Equal((3, 110.0), (best.Reps, best.WeightKg)); // 3×110 (e1RM 121) beats 5×100 (e1RM 116.7)
        Assert.Equal(0, FitnessMath.Volume(Cardio("Run", 5, 30)));
    }

    [Fact]
    public void Records_skip_the_baseline_and_catch_improvements()
    {
        var report = FitnessMath.Analyse(
        [
            W(1, "2026-11-02", 60, Lift("Bench press", (5, 80)), Cardio("Run", 5, 30)),
            W(2, "2026-11-09", 55, Lift("bench press", (5, 85)), Cardio("Run", 3, 15), Cardio("Run", 0.5, 2)),
            W(3, "2026-11-16", 50, Lift("Bench press", (5, 82.5)), Cardio("Run", 8, 52)),
        ]);
        var bench = Assert.Single(report.Exercises);
        Assert.Equal("Bench press", bench.Name); // grouped case-insensitively under the first spelling
        Assert.Equal(3, bench.Points.Count);
        Assert.Equal(Math.Round(85 * (1 + 5 / 30.0), 1), bench.BestE1rmKg);

        Assert.DoesNotContain(report.Records, r => r.WorkoutId == 1); // first session is a baseline
        Assert.Contains(report.Records, r => r.WorkoutId == 2 && r.Kind == "e1rm" && r.Exercise == "Bench press");
        Assert.Contains(report.Records, r => r.WorkoutId == 2 && r.Kind == "weight" && r.Value == 85);
        Assert.DoesNotContain(report.Records, r => r.WorkoutId == 3 && r.Kind is "e1rm" or "weight");
        // 3 km in 15 min (5:00/km) beats 6:00/km; the 0.5 km sprint is too short to count.
        Assert.Contains(report.Records, r => r.WorkoutId == 2 && r.Kind == "pace" && r.Value == 5 && r.Previous == 6);
        Assert.Single(report.Records, r => r.Kind == "pace");
        Assert.Contains(report.Records, r => r.WorkoutId == 3 && r.Kind == "distance" && r.Value == 8);

        var run = Assert.Single(report.Cardio);
        Assert.Equal(8, run.LongestKm);
        Assert.Equal(5, run.FastestPace);
    }

    [Fact]
    public void Weekly_totals_and_summary_compare_with_last_week()
    {
        // 2026-12-21 is a Monday.
        Assert.Equal(new DateTime(2026, 12, 21), FitnessMath.WeekStart(new DateTime(2026, 12, 27)));
        Assert.Equal(new DateTime(2026, 12, 21), FitnessMath.WeekStart(new DateTime(2026, 12, 21)));
        var report = FitnessMath.Analyse(
        [
            W(1, "2026-12-15", 40, Lift("Squat", (5, 100))),
            W(2, "2026-12-22", 50, Lift("Squat", (5, 110))),
            W(3, "2026-12-27", 30, Cardio("Ride", 20, 45)),
        ]);
        Assert.Equal(2, report.Weekly.Count);
        var json = JsonSerializer.SerializeToElement(FitnessMath.WeekSummary(report, new DateTime(2026, 12, 24)), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(2, json.GetProperty("thisWeek").GetProperty("sessions").GetInt32());
        Assert.Equal(80, json.GetProperty("thisWeek").GetProperty("minutes").GetDouble());
        Assert.Equal(550, json.GetProperty("thisWeek").GetProperty("volumeKg").GetDouble());
        Assert.Equal(20, json.GetProperty("thisWeek").GetProperty("distanceKm").GetDouble());
        Assert.Equal(500, json.GetProperty("lastWeek").GetProperty("volumeKg").GetDouble());
        Assert.Equal(2, json.GetProperty("records").GetArrayLength()); // squat e1RM and heaviest set
    }

    [Fact]
    public void Body_weight_trend_is_a_seven_day_mean()
    {
        var trend = FitnessMath.Trend(
        [
            new BodyWeightRow { Id = 1, Date = "2026-12-01", WeightKg = 80 },
            new BodyWeightRow { Id = 2, Date = "2026-12-03", WeightKg = 79 },
            new BodyWeightRow { Id = 3, Date = "2026-12-10", WeightKg = 78 },
        ]);
        Assert.Equal([80, 79.5, 78], trend.Select(t => t.Trend));
    }
}

public class FitnessApiTests : IClassFixture<AppFactory>
{
    private readonly AppFactory _factory;
    public FitnessApiTests(AppFactory factory) => _factory = factory;

    private static object Workout(string date, double kg) => new
    {
        date, type = "strength", durationMin = 45, effort = 7,
        entries = new object[]
        {
            new { exercise = "Deadlift", kind = "strength", sets = new[] { new { reps = 5, weightKg = kg }, new { reps = 0, weightKg = 0.0 } } },
            new { exercise = "Run", kind = "cardio", distanceKm = 4.0, durationMin = 22.0, sets = Array.Empty<object>() },
        },
    };

    [Fact]
    public async Task Workouts_round_trip_with_derived_numbers_and_stay_private()
    {
        var (client, _) = await _factory.SignedInAsync();
        var (other, _) = await _factory.SignedInAsync();

        var w = await JsonAsync(await client.PostAsJsonAsync("/api/fitness/workouts", Workout(Day(-7), 120)));
        var id = w.GetProperty("id").GetInt32();
        var lift = w.GetProperty("entries")[0];
        Assert.Single(lift.GetProperty("sets").EnumerateArray()); // the empty set is dropped
        Assert.Equal(140, lift.GetProperty("e1rmKg").GetDouble());
        Assert.Equal(600, lift.GetProperty("volumeKg").GetDouble());
        Assert.Equal(5.5, w.GetProperty("entries")[1].GetProperty("paceMinPerKm").GetDouble());

        await JsonAsync(await client.PostAsJsonAsync("/api/fitness/workouts", new { date = "27/12/2026", type = "strength" }), HttpStatusCode.BadRequest);
        await JsonAsync(await client.PostAsJsonAsync("/api/fitness/workouts", new { date = Day(0), type = "yoga" }), HttpStatusCode.BadRequest);
        await JsonAsync(await client.PostAsJsonAsync("/api/fitness/workouts", new { date = Day(0), type = "run", effort = 11 }), HttpStatusCode.BadRequest);

        var updated = await JsonAsync(await client.PutAsJsonAsync($"/api/fitness/workouts/{id}", Workout(Day(-7), 125)));
        Assert.Equal(125, updated.GetProperty("entries")[0].GetProperty("sets")[0].GetProperty("weightKg").GetDouble());

        await JsonAsync(await other.GetAsync($"/api/fitness/workouts/{id}"), HttpStatusCode.NotFound);
        await JsonAsync(await other.PutAsJsonAsync($"/api/fitness/workouts/{id}", Workout(Day(0), 1)), HttpStatusCode.NotFound);
        await JsonAsync(await other.DeleteAsync($"/api/fitness/workouts/{id}"), HttpStatusCode.NotFound);
        Assert.Equal(0, (await JsonAsync(await other.GetAsync("/api/fitness/workouts"))).GetArrayLength());

        var repeat = await JsonAsync(await client.PostAsync($"/api/fitness/workouts/repeat-last?date={Day(0)}", null));
        Assert.Equal(Day(0), repeat.GetProperty("date").GetString());
        Assert.Equal("Deadlift", repeat.GetProperty("entries")[0].GetProperty("exercise").GetString());
        await JsonAsync(await other.PostAsync("/api/fitness/workouts/repeat-last", null), HttpStatusCode.NotFound);

        var progress = await JsonAsync(await client.GetAsync("/api/fitness/progress"));
        var deadlift = progress.GetProperty("exercises").EnumerateArray().Single(e => e.GetProperty("name").GetString() == "Deadlift");
        Assert.Equal(2, deadlift.GetProperty("points").GetArrayLength());
        var summary = await JsonAsync(await client.GetAsync($"/api/fitness/summary?date={Day(0)}"));
        Assert.True(summary.GetProperty("thisWeek").GetProperty("sessions").GetInt32() >= 1);

        await JsonAsync(await client.DeleteAsync($"/api/fitness/workouts/{id}"));
        Assert.Single((await JsonAsync(await client.GetAsync("/api/fitness/workouts"))).EnumerateArray());
    }

    [Fact]
    public async Task Settings_library_routines_and_body_weight()
    {
        var (client, _) = await _factory.SignedInAsync();
        var (other, _) = await _factory.SignedInAsync();
        Assert.Equal("kg", (await JsonAsync(await client.GetAsync("/api/fitness/settings"))).GetProperty("unit").GetString());
        await JsonAsync(await client.PutAsJsonAsync("/api/fitness/settings", new { unit = "lb" }));
        await JsonAsync(await client.PutAsJsonAsync("/api/fitness/settings", new { unit = "lb" }));
        Assert.Equal("lb", (await JsonAsync(await client.GetAsync("/api/fitness/settings"))).GetProperty("unit").GetString());
        Assert.Equal("kg", (await JsonAsync(await other.GetAsync("/api/fitness/settings"))).GetProperty("unit").GetString());
        await JsonAsync(await client.PutAsJsonAsync("/api/fitness/settings", new { unit = "stone" }), HttpStatusCode.BadRequest);

        var library = await JsonAsync(await client.GetAsync("/api/fitness/exercises"));
        Assert.Contains(library.EnumerateArray(), e => e.GetProperty("name").GetString() == "Bench press" && !e.GetProperty("custom").GetBoolean());
        var mine = await JsonAsync(await client.PostAsJsonAsync("/api/fitness/exercises", new { name = "Sled push", kind = "strength" }));
        await JsonAsync(await client.PostAsJsonAsync("/api/fitness/exercises", new { name = "bench press" }), HttpStatusCode.BadRequest);
        await JsonAsync(await other.DeleteAsync($"/api/fitness/exercises/{mine.GetProperty("id").GetInt32()}"), HttpStatusCode.NotFound);
        await JsonAsync(await client.DeleteAsync($"/api/fitness/exercises/{mine.GetProperty("id").GetInt32()}"));

        var routine = await JsonAsync(await client.PostAsJsonAsync("/api/fitness/routines", new { name = "Push day", type = "strength", entries = new[] { new { exercise = "Bench press", kind = "strength", sets = new[] { new { reps = 8, weightKg = 60.0 } } } } }));
        await JsonAsync(await client.PostAsJsonAsync("/api/fitness/routines", new { name = "Empty", entries = Array.Empty<object>() }), HttpStatusCode.BadRequest);
        Assert.Single((await JsonAsync(await client.GetAsync("/api/fitness/routines"))).EnumerateArray());
        await JsonAsync(await other.DeleteAsync($"/api/fitness/routines/{routine.GetProperty("id").GetInt32()}"), HttpStatusCode.NotFound);

        await JsonAsync(await client.PostAsJsonAsync("/api/fitness/body-weight", new { date = Day(-2), weightKg = 80.0 }));
        var bw = await JsonAsync(await client.PostAsJsonAsync("/api/fitness/body-weight", new { date = Day(0), weightKg = 79.0 }));
        await JsonAsync(await client.PostAsJsonAsync("/api/fitness/body-weight", new { date = Day(0), weightKg = 5.0 }), HttpStatusCode.BadRequest);
        var list = await JsonAsync(await client.GetAsync("/api/fitness/body-weight"));
        Assert.Equal(79.5, list[1].GetProperty("trendKg").GetDouble());
        await JsonAsync(await other.DeleteAsync($"/api/fitness/body-weight/{bw.GetProperty("id").GetInt32()}"), HttpStatusCode.NotFound);
        await JsonAsync(await client.DeleteAsync($"/api/fitness/body-weight/{bw.GetProperty("id").GetInt32()}"));
    }

    [Fact]
    public async Task Every_endpoint_needs_a_session()
    {
        var anon = _factory.CreateClient();
        foreach (var path in new[] { "/api/fitness/workouts", "/api/fitness/food", "/api/fitness/settings", "/api/fitness/progress" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(path)).StatusCode);
    }
}

/// <summary>
/// Meals come from Kitchen Manager's own database in the sibling data folder
/// (&lt;data root&gt;/kitchen-manager/app.db), read-only, matched by account email.
/// </summary>
public class KitchenMealsTests : IClassFixture<AppFactory>
{
    private readonly AppFactory _factory;
    public KitchenMealsTests(AppFactory factory) => _factory = factory;

    private const string KitchenUsers = @"CREATE TABLE ""Users"" (""Id"" TEXT NOT NULL PRIMARY KEY, ""Email"" TEXT NOT NULL, ""Name"" TEXT NOT NULL)";
    private const string KitchenMealLog = @"CREATE TABLE ""MealLog"" (""Id"" INTEGER PRIMARY KEY AUTOINCREMENT, ""UserId"" TEXT NOT NULL, ""LoggedDate"" TEXT, ""Title"" TEXT, ""Calories"" REAL, ""Protein"" REAL, ""Carbs"" REAL, ""Fat"" REAL, ""ItemsJson"" TEXT, ""HealthNote"" TEXT, ""ImageData"" TEXT, ""CreatedAt"" TEXT)";

    [Fact]
    public async Task Food_reads_kitchen_managers_meal_log_for_the_same_account_only_and_never_writes_it()
    {
        var email = $"cook-{Guid.NewGuid():N}@example.com";
        var (client, _) = await _factory.SignedInAsync(email);
        var (other, _) = await _factory.SignedInAsync();
        var today = Day(0);
        var path = TestRoot.SiblingDb("kitchen-manager", KitchenUsers, KitchenMealLog,
            $@"INSERT INTO ""Users"" VALUES ('k-1', '{email.ToUpperInvariant()}', 'Cook'), ('k-2', 'someone@example.com', 'Else')",
            $@"INSERT INTO ""MealLog"" (""UserId"", ""LoggedDate"", ""Title"", ""Calories"", ""Protein"", ""Carbs"", ""Fat"") VALUES ('k-1', '{today}', 'Oats', 400, 15, 60, 8)",
            $@"INSERT INTO ""MealLog"" (""UserId"", ""LoggedDate"", ""Title"", ""Calories"", ""Protein"", ""Carbs"", ""Fat"") VALUES ('k-1', '{today}', 'Curry', 650, 30, 70, 25)",
            $@"INSERT INTO ""MealLog"" (""UserId"", ""LoggedDate"", ""Title"", ""Calories"") VALUES ('k-1', '{Day(-40)}', 'Too old', 5000)",
            $@"INSERT INTO ""MealLog"" (""UserId"", ""LoggedDate"", ""Title"", ""Calories"") VALUES ('k-2', '{today}', 'Not mine', 9999)");
        var before = SHA256.HashData(File.ReadAllBytes(path));
        await JsonAsync(await client.PostAsJsonAsync("/api/fitness/workouts", new { date = today, type = "walk", durationMin = 30 }));

        var food = await JsonAsync(await client.GetAsync("/api/fitness/food?days=7"));
        Assert.True(food.GetProperty("connected").GetBoolean());
        var day = food.GetProperty("days")[0];
        Assert.Equal(today, day.GetProperty("date").GetString());
        Assert.Equal(1050, day.GetProperty("calories").GetDouble());
        Assert.Equal(45, day.GetProperty("protein").GetDouble());
        Assert.Equal(2, day.GetProperty("meals").GetInt32());
        Assert.Equal(30, day.GetProperty("minutes").GetDouble());
        Assert.Equal(7, food.GetProperty("days").GetArrayLength());
        // Seen from a time zone a day ahead, today's meals are yesterday's row.
        var ahead = await JsonAsync(await client.GetAsync($"/api/fitness/food?days=7&today={Day(1)}"));
        Assert.Equal(Day(1), ahead.GetProperty("days")[0].GetProperty("date").GetString());
        Assert.Equal(1050, ahead.GetProperty("days")[1].GetProperty("calories").GetDouble());
        Assert.DoesNotContain(food.GetProperty("days").EnumerateArray(), d => d.GetProperty("calories").GetDouble() >= 5000);

        // Another account here has no Kitchen Manager account: nothing of anyone else's shows.
        var theirs = await JsonAsync(await other.GetAsync("/api/fitness/food"));
        Assert.All(theirs.GetProperty("days").EnumerateArray(), d => Assert.Equal(0, d.GetProperty("calories").GetDouble()));
        Assert.Contains("No meals", theirs.GetProperty("note").GetString());

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(path)));
        Assert.False(File.Exists(path + "-wal"));
    }

    private static AppFactory WithKitchenDb(string path)
    {
        var f = new AppFactory();
        f.Settings["Siblings:KitchenManagerDb"] = path;
        return f;
    }

    [Fact]
    public async Task A_missing_kitchen_database_means_not_set_up_and_the_page_still_works()
    {
        using var f = WithKitchenDb(Path.Combine(TestRoot.Root, "no-such-app", "app.db"));
        var (client, _) = await f.SignedInAsync();
        var food = await JsonAsync(await client.GetAsync("/api/fitness/food?days=3"));
        Assert.False(food.GetProperty("connected").GetBoolean());
        Assert.Equal(KitchenMeals.NotSetUp, food.GetProperty("note").GetString());
        Assert.Equal(3, food.GetProperty("days").GetArrayLength());
    }

    [Theory]
    [InlineData("users-only")]
    [InlineData("old-columns")]
    [InlineData("not-sqlite")]
    public async Task A_kitchen_database_without_the_meal_log_means_not_set_up(string shape)
    {
        var dir = Directory.CreateDirectory(Path.Combine(TestRoot.Root, "fixtures", shape)).FullName;
        var path = Path.Combine(dir, "app.db");
        if (shape == "not-sqlite") File.WriteAllText(path, "this is not a database");
        else
        {
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False");
            conn.Open();
            using var c = conn.CreateCommand();
            c.CommandText = shape == "users-only" ? KitchenUsers : KitchenUsers + @"; CREATE TABLE ""MealLog"" (""Id"" INTEGER PRIMARY KEY, ""UserId"" TEXT, ""LoggedDate"" TEXT, ""Calories"" REAL)";
            c.ExecuteNonQuery();
        }
        using var f = WithKitchenDb(path);
        var (client, _) = await f.SignedInAsync();
        var food = await JsonAsync(await client.GetAsync("/api/fitness/food"));
        Assert.False(food.GetProperty("connected").GetBoolean());
        Assert.Equal(KitchenMeals.NotSetUp, food.GetProperty("note").GetString());
    }
}
