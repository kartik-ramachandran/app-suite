namespace FitnessLog.Api.Features;

public static class WorkoutTypes
{
    public static readonly string[] All = ["strength", "run", "ride", "walk", "swim", "class", "other"];
}

/// <summary>One set: reps at a weight. Weights are stored in kilograms; the page converts for display.</summary>
public sealed class SetEntry
{
    public int Reps { get; set; }
    public double WeightKg { get; set; }
}

/// <summary>An exercise within a workout: strength (sets) or cardio (distance and time).</summary>
public sealed class WorkoutEntry
{
    public string Exercise { get; set; } = "";
    public string Kind { get; set; } = "strength";
    public List<SetEntry> Sets { get; set; } = [];
    public double? DistanceKm { get; set; }
    public double? DurationMin { get; set; }
    public string? Notes { get; set; }
}

public sealed class WorkoutInput
{
    public string? Date { get; set; }
    public string? Type { get; set; }
    public double? DurationMin { get; set; }
    public int? Effort { get; set; }
    public string? Notes { get; set; }
    public List<WorkoutEntry>? Entries { get; set; }
}

public sealed class RoutineInput
{
    public string? Name { get; set; }
    public string? Type { get; set; }
    public List<WorkoutEntry>? Entries { get; set; }
}

public sealed class ExerciseInput { public string? Name { get; set; } public string? Kind { get; set; } public string? Muscle { get; set; } }
public sealed class BodyWeightInput { public string? Date { get; set; } public double? WeightKg { get; set; } }
public sealed class SettingsInput { public string? Unit { get; set; } }

/// <summary>A workout as the maths sees it.</summary>
public sealed record Workout(int Id, DateTime Date, string Type, double DurationMin, IReadOnlyList<WorkoutEntry> Entries);

public sealed class WorkoutRow
{
    public int Id { get; set; }
    public string Date { get; set; } = "";
    public string Type { get; set; } = "other";
    public double? DurationMin { get; set; }
    public int? Effort { get; set; }
    public string? Notes { get; set; }
    public string EntriesJson { get; set; } = "[]";
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
}

public sealed class RoutineRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "strength";
    public string EntriesJson { get; set; } = "[]";
    public string CreatedAt { get; set; } = "";
}

public sealed class ExerciseRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "strength";
    public string? Muscle { get; set; }
}

public sealed class BodyWeightRow
{
    public int Id { get; set; }
    public string Date { get; set; } = "";
    public double WeightKg { get; set; }
}

public sealed class SettingsRow { public string Unit { get; set; } = "kg"; }

public sealed class MealDayRow
{
    public string? LoggedDate { get; set; }
    public double? Calories { get; set; }
    public double? Protein { get; set; }
    public double? Carbs { get; set; }
    public double? Fat { get; set; }
}
