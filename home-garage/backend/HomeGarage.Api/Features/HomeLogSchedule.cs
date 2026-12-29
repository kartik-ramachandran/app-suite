namespace HomeGarage.Api.Features;

/// <summary>An odometer reading at a date (from a reading or a service record).</summary>
internal readonly record struct OdometerPoint(DateTime Date, int Odometer);

/// <summary>When the next service falls due, and why.</summary>
/// <param name="DueDate">The day it's due: the earlier of the time and distance limits. Null when it can't be worked out.</param>
/// <param name="DueOdometer">The reading the distance limit falls at, when there is one.</param>
/// <param name="By">"time", "distance" or null.</param>
/// <param name="DistanceDateEstimated">True when the distance date is projected from recent driving.</param>
internal sealed record NextService(DateTime? DueDate, int? DueOdometer, string? By, bool DistanceDateEstimated);

/// <summary>Due-date and recurrence arithmetic for the home and vehicle logbook. Pure.</summary>
internal static class HomeLogSchedule
{
    /// <summary>
    /// <paramref name="from"/> plus <paramref name="months"/>, clamped to the end of
    /// a shorter month: 31 Jan + 1 month is 28 Feb (29 in a leap year), and
    /// 29 Feb + 12 months is 28 Feb.
    /// </summary>
    public static DateTime AddMonths(DateTime from, int months) => from.Date.AddMonths(months);

    /// <summary>The next due date for a task repeating every <paramref name="everyMonths"/> months, counted from when it was last done.</summary>
    public static DateTime? NextDue(DateTime? lastDone, int? everyMonths, DateTime? fallbackStart = null)
    {
        if (everyMonths is not > 0) return null;
        if (lastDone is { } d) return AddMonths(d, everyMonths.Value);
        return fallbackStart?.Date;
    }

    /// <summary>
    /// The next service: every N months and/or every N distance units after the
    /// last service, whichever comes first. When only the distance is known its
    /// date is projected from the average daily distance over the readings, if at
    /// least two readings two weeks apart exist; when the reading already passed
    /// the limit, it's due today.
    /// </summary>
    public static NextService ComputeNextService(DateTime? lastServiceDate, int? lastServiceOdometer, int? everyMonths, int? everyDistance,
        IEnumerable<OdometerPoint> readings, DateTime today)
    {
        if (lastServiceDate == null) return new NextService(null, null, null, false);
        today = today.Date;

        DateTime? byTime = everyMonths is > 0 ? AddMonths(lastServiceDate.Value, everyMonths.Value) : null;

        int? dueOdo = everyDistance is > 0 && lastServiceOdometer is { } o ? o + everyDistance.Value : null;
        DateTime? byDistance = null;
        var estimated = false;
        if (dueOdo != null)
        {
            var points = readings.OrderBy(r => r.Date).ThenBy(r => r.Odometer).ToList();
            var latest = points.Count > 0 ? points[^1] : (OdometerPoint?)null;
            if (latest is { } l && l.Odometer >= dueOdo) byDistance = today;
            else if (DailyRate(points) is { } rate && latest is { } last)
            {
                var days = Math.Ceiling((dueOdo.Value - last.Odometer) / rate);
                if (days < 365 * 20) { byDistance = last.Date.AddDays(days); estimated = true; }
                if (byDistance < today) byDistance = today;
            }
        }

        if (byTime == null && byDistance == null) return new NextService(null, dueOdo, dueOdo != null ? "distance" : null, false);
        if (byDistance != null && (byTime == null || byDistance < byTime))
            return new NextService(byDistance, dueOdo, "distance", estimated);
        return new NextService(byTime, dueOdo, "time", false);
    }

    /// <summary>Average distance per day across the readings, or null if there isn't enough history.</summary>
    public static double? DailyRate(IReadOnlyList<OdometerPoint> points)
    {
        if (points.Count < 2) return null;
        var first = points[0];
        var last = points[^1];
        var days = (last.Date - first.Date).TotalDays;
        var distance = last.Odometer - first.Odometer;
        if (days < 14 || distance <= 0) return null;
        return distance / days;
    }
}
