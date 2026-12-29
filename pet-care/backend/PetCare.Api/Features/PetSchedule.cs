namespace PetCare.Api.Features;

/// <summary>Due-date arithmetic for pet care. Pure.</summary>
internal static class PetSchedule
{
    public static readonly string[] Units = ["days", "weeks", "months", "years"];

    /// <summary>
    /// When a treatment given on <paramref name="given"/> is next due, every
    /// <paramref name="value"/> <paramref name="unit"/>. Months and years clamp to
    /// the end of a shorter month (31 Jan + 1 month = 28/29 Feb; 29 Feb + 1 year = 28 Feb).
    /// </summary>
    public static DateTime? NextDue(DateTime? given, int? value, string? unit)
    {
        if (given is not { } g || value is not > 0) return null;
        return (unit ?? "months") switch
        {
            "days" => g.Date.AddDays(value.Value),
            "weeks" => g.Date.AddDays(7 * value.Value),
            "years" => g.Date.AddYears(value.Value),
            _ => g.Date.AddMonths(value.Value),
        };
    }

    /// <summary>The yearly checkup date: a year after the last visit, or null when there's no visit to count from.</summary>
    public static DateTime? CheckupDue(DateTime? lastVisit) => lastVisit?.Date.AddMonths(12);

    /// <summary>Age in whole years and months on <paramref name="today"/>.</summary>
    public static (int Years, int Months)? Age(DateTime? birth, DateTime today)
    {
        if (birth is not { } b || b > today) return null;
        var months = (today.Year - b.Year) * 12 + today.Month - b.Month - (today.Day < b.Day ? 1 : 0);
        return (months / 12, months % 12);
    }
}
