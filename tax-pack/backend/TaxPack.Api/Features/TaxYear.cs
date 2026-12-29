namespace TaxPack.Api.Features;

public sealed record TaxYearPreset(string Key, string Label, int Month, int Day, string Country);

public sealed record TaxYearRange(int StartYear, string Label, DateTime Start, DateTime End)
{
    public bool Contains(DateTime d) => d.Date >= Start && d.Date <= End;
}

/// <summary>
/// Tax years by start date. A year is named by the calendar year it starts
/// in; one that starts on 1 January is that calendar year ("2026"), any other
/// spans two ("2025–26").
/// </summary>
public static class TaxYear
{
    public static readonly TaxYearPreset[] Presets =
    {
        new("nz", "New Zealand (1 April)", 4, 1, "New Zealand"),
        new("au", "Australia (1 July)", 7, 1, "Australia"),
        new("uk", "United Kingdom (6 April)", 4, 6, "the United Kingdom"),
        new("us", "United States (calendar year)", 1, 1, "the United States"),
    };

    public static TaxYearPreset Default => Presets[0];

    /// <summary>True for a start day that exists every year (no 29 February).</summary>
    public static bool IsValidStart(int month, int day) =>
        month is >= 1 and <= 12 && day >= 1 && day <= (month == 2 ? 28 : DateTime.DaysInMonth(2025, month));

    public static TaxYearRange For(int startYear, int month, int day)
    {
        var start = new DateTime(startYear, month, day);
        var end = start.AddYears(1).AddDays(-1);
        var label = month == 1 && day == 1 ? $"{startYear}" : $"{startYear}–{(startYear + 1) % 100:00}";
        return new TaxYearRange(startYear, label, start, end);
    }

    /// <summary>The start year of the tax year that <paramref name="date"/> falls in.</summary>
    public static int StartYearOf(DateTime date, int month, int day) =>
        date.Date >= new DateTime(date.Year, month, day) ? date.Year : date.Year - 1;
}
