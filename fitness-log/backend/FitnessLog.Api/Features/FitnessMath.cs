namespace FitnessLog.Api.Features;

public sealed record StrengthPoint(string Date, int WorkoutId, int BestReps, double BestWeightKg, double E1rmKg, double VolumeKg);
public sealed record CardioPoint(string Date, int WorkoutId, double DistanceKm, double DurationMin, double? PaceMinPerKm);
public sealed record ExerciseProgress(string Name, List<StrengthPoint> Points, double BestE1rmKg, double HeaviestKg);
public sealed record CardioProgress(string Name, List<CardioPoint> Points, double LongestKm, double? FastestPace);
public sealed record WeekTotals(string WeekStart, int Sessions, double Minutes, double VolumeKg, double DistanceKm);
public sealed record PersonalRecord(string Date, int WorkoutId, string Exercise, string Kind, double Value, double? Previous);
public sealed record ProgressReport(List<ExerciseProgress> Exercises, List<CardioProgress> Cardio, List<WeekTotals> Weekly, List<PersonalRecord> Records);

/// <summary>
/// Training maths: estimated one-rep max, pace, volume, weekly totals and
/// personal records. Pure, so it is tested directly. Units are kg and km.
/// </summary>
public static class FitnessMath
{
    /// <summary>Distance a cardio effort must cover before its pace can count as a record.</summary>
    public const double MinPaceRecordKm = 1.0;

    /// <summary>Epley's estimate: w × (1 + reps / 30); a single is the weight itself.</summary>
    public static double Epley(double weightKg, int reps)
    {
        if (weightKg <= 0 || reps <= 0) return 0;
        if (reps == 1) return weightKg;
        return weightKg * (1 + reps / 30.0);
    }

    /// <summary>Minutes per km, or null when either value is missing.</summary>
    public static double? Pace(double? distanceKm, double? minutes) =>
        distanceKm is > 0 && minutes is > 0 ? minutes.Value / distanceKm.Value : null;

    public static double Volume(WorkoutEntry e) => e.Kind == "strength" ? e.Sets.Sum(s => Math.Max(0, s.Reps) * Math.Max(0, s.WeightKg)) : 0;

    public static double Volume(Workout w) => w.Entries.Sum(Volume);

    /// <summary>The set with the highest estimated 1RM (ties: the heavier set).</summary>
    public static SetEntry? BestSet(WorkoutEntry e) =>
        e.Sets.Where(s => s.Reps > 0 && s.WeightKg > 0)
            .OrderByDescending(s => Epley(s.WeightKg, s.Reps)).ThenByDescending(s => s.WeightKg)
            .FirstOrDefault();

    /// <summary>Monday of the week containing <paramref name="d"/>.</summary>
    public static DateTime WeekStart(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    public static DateTime Day(string yyyyMmDd) =>
        DateTime.ParseExact(yyyyMmDd, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static string Key(string name) => name.Trim().ToLowerInvariant();
    private static string D(DateTime d) => d.ToString("yyyy-MM-dd");

    public static ProgressReport Analyse(IEnumerable<Workout> workouts)
    {
        var ordered = workouts.OrderBy(w => w.Date).ThenBy(w => w.Id).ToList();
        var strength = new Dictionary<string, (string Name, List<StrengthPoint> Points, double BestE1rm, double Heaviest)>();
        var cardio = new Dictionary<string, (string Name, List<CardioPoint> Points, double Longest, double? Fastest)>();
        var records = new List<PersonalRecord>();

        foreach (var w in ordered)
        {
            foreach (var e in w.Entries)
            {
                if (string.IsNullOrWhiteSpace(e.Exercise)) continue;
                var key = Key(e.Exercise);
                if (e.Kind == "strength")
                {
                    var best = BestSet(e);
                    if (best is null) continue;
                    var e1rm = Math.Round(Epley(best.WeightKg, best.Reps), 1);
                    var heaviest = e.Sets.Max(s => s.WeightKg);
                    var point = new StrengthPoint(D(w.Date), w.Id, best.Reps, best.WeightKg, e1rm, Volume(e));
                    if (!strength.TryGetValue(key, out var s))
                    {
                        strength[key] = (e.Exercise.Trim(), [point], e1rm, heaviest);
                        continue; // the first session is a baseline, not a record
                    }
                    if (e1rm > s.BestE1rm) records.Add(new PersonalRecord(D(w.Date), w.Id, s.Name, "e1rm", e1rm, s.BestE1rm));
                    if (heaviest > s.Heaviest) records.Add(new PersonalRecord(D(w.Date), w.Id, s.Name, "weight", heaviest, s.Heaviest));
                    s.Points.Add(point);
                    strength[key] = (s.Name, s.Points, Math.Max(s.BestE1rm, e1rm), Math.Max(s.Heaviest, heaviest));
                }
                else
                {
                    var distance = e.DistanceKm ?? 0;
                    var minutes = e.DurationMin ?? 0;
                    if (distance <= 0 && minutes <= 0) continue;
                    var pace = Pace(distance, minutes);
                    var point = new CardioPoint(D(w.Date), w.Id, distance, minutes, pace is null ? null : Math.Round(pace.Value, 2));
                    var paceCounts = pace is not null && distance >= MinPaceRecordKm;
                    if (!cardio.TryGetValue(key, out var c))
                    {
                        cardio[key] = (e.Exercise.Trim(), [point], distance, paceCounts ? pace : null);
                        continue;
                    }
                    if (distance > c.Longest && c.Longest > 0) records.Add(new PersonalRecord(D(w.Date), w.Id, c.Name, "distance", distance, c.Longest));
                    if (paceCounts && c.Fastest is { } f && pace < f) records.Add(new PersonalRecord(D(w.Date), w.Id, c.Name, "pace", Math.Round(pace!.Value, 2), Math.Round(f, 2)));
                    c.Points.Add(point);
                    var fastest = paceCounts ? (c.Fastest is null ? pace : Math.Min(c.Fastest.Value, pace!.Value)) : c.Fastest;
                    cardio[key] = (c.Name, c.Points, Math.Max(c.Longest, distance), fastest);
                }
            }
        }

        var weekly = ordered.GroupBy(w => WeekStart(w.Date)).OrderBy(g => g.Key)
            .Select(g => new WeekTotals(D(g.Key), g.Count(), g.Sum(w => w.DurationMin), Math.Round(g.Sum(Volume), 1),
                Math.Round(g.Sum(w => w.Entries.Where(e => e.Kind != "strength").Sum(e => e.DistanceKm ?? 0)), 2)))
            .ToList();

        return new ProgressReport(
            strength.Values.OrderBy(s => s.Name).Select(s => new ExerciseProgress(s.Name, s.Points, s.BestE1rm, s.Heaviest)).ToList(),
            cardio.Values.OrderBy(c => c.Name).Select(c => new CardioProgress(c.Name, c.Points, c.Longest, c.Fastest is null ? null : Math.Round(c.Fastest.Value, 2))).ToList(),
            weekly,
            records.OrderByDescending(r => r.Date).ToList());
    }

    /// <summary>A week's totals beside the previous week's, with the records set in it.</summary>
    public static object WeekSummary(ProgressReport report, DateTime anyDayInWeek)
    {
        var start = WeekStart(anyDayInWeek);
        var thisKey = D(start);
        var lastKey = D(start.AddDays(-7));
        var empty = new WeekTotals("", 0, 0, 0, 0);
        var current = report.Weekly.FirstOrDefault(w => w.WeekStart == thisKey) ?? empty with { WeekStart = thisKey };
        var previous = report.Weekly.FirstOrDefault(w => w.WeekStart == lastKey) ?? empty with { WeekStart = lastKey };
        var end = D(start.AddDays(6));
        var records = report.Records.Where(r => string.CompareOrdinal(r.Date, thisKey) >= 0 && string.CompareOrdinal(r.Date, end) <= 0).ToList();
        return new { thisWeek = current, lastWeek = previous, records, weekEnd = end };
    }

    /// <summary>For each weigh-in, the mean of the weigh-ins in the seven days up to it.</summary>
    public static List<(BodyWeightRow Row, double Trend)> Trend(IEnumerable<BodyWeightRow> rows)
    {
        var list = rows.OrderBy(r => r.Date, StringComparer.Ordinal).ToList();
        var result = new List<(BodyWeightRow, double)>();
        foreach (var r in list)
        {
            var day = Day(r.Date);
            var window = list.Where(x => { var d = Day(x.Date); return d <= day && d > day.AddDays(-7); }).ToList();
            result.Add((r, Math.Round(window.Average(x => x.WeightKg), 2)));
        }
        return result;
    }
}
