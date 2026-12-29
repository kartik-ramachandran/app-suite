using PetCare.Api.Controllers;
using PetCare.Api.Features;
using PetCare.Api.Services;

namespace PetCare.Api.Tests;

public class PetScheduleTests
{
    private static readonly DateTime Today = new(2026, 12, 29);

    [Theory]
    [InlineData(10, "days", "2027-01-10")]
    [InlineData(3, "weeks", "2027-01-21")]
    [InlineData(1, "months", "2027-01-31")]
    [InlineData(1, "years", "2027-12-31")]
    public void Next_due_counts_the_interval_from_the_date_given(int value, string unit, string expected) =>
        Assert.Equal(DateTime.Parse(expected), PetSchedule.NextDue(new DateTime(2026, 12, 31), value, unit));

    [Fact]
    public void Months_and_years_clamp_to_short_months()
    {
        Assert.Equal(new DateTime(2027, 2, 28), PetSchedule.NextDue(new DateTime(2027, 1, 31), 1, "months"));
        Assert.Equal(new DateTime(2029, 2, 28), PetSchedule.NextDue(new DateTime(2028, 2, 29), 1, "years"));
        Assert.Null(PetSchedule.NextDue(null, 1, "months"));
        Assert.Null(PetSchedule.NextDue(Today, 0, "months"));
    }

    [Fact]
    public void Age_is_whole_years_and_months()
    {
        Assert.Equal((3, 10), PetSchedule.Age(new DateTime(2023, 1, 30), Today));
        Assert.Null(PetSchedule.Age(Today.AddDays(1), Today));
    }

    [Fact]
    public void Dose_times_are_valid_sorted_and_unique()
    {
        Assert.Equal("08:00,20:00", PetsController.Times(["20:00", "08:00", "8am", "08:00", "25:00"]));
        Assert.Null(PetsController.Times([]));
    }
}

public class PetUpcomingTests
{
    private static readonly DateTime Today = new(2026, 12, 29);
    private static readonly PetRow Rex = new() { Id = 3, Name = "Rex" };

    [Fact]
    public void Only_the_latest_dose_of_a_treatment_counts()
    {
        var treatments = new[]
        {
            new TreatmentRow { Id = 1, PetId = 3, Name = "Rabies vaccine", DateGiven = "2025-01-10", NextDue = "2026-01-10" },
            new TreatmentRow { Id = 2, PetId = 3, Name = "rabies vaccine ", DateGiven = "2026-01-12", NextDue = "2027-01-12" },
            new TreatmentRow { Id = 3, PetId = 9, Name = "Flea", DateGiven = "2026-12-01", NextDue = "2027-01-01" },
        };
        var row = Assert.Single(PetUpcoming.PetRows(Rex, treatments, [], [], Today));
        Assert.Equal(("pet:3:treatment:2", "Rex: rabies vaccine  due", "2027-01-12", "/?pet=3"), (row.ItemId, row.Title, row.Date, row.Route));
    }

    [Fact]
    public void Courses_ending_from_today_and_the_checkup_a_year_after_the_last_visit()
    {
        var meds = new[]
        {
            new MedicationRow { Id = 5, PetId = 3, Name = "Antibiotics", EndDate = "2027-01-05" },
            new MedicationRow { Id = 6, PetId = 3, Name = "Old course", EndDate = "2026-12-01" },
        };
        var visits = new[] { new VisitRow { Id = 1, PetId = 3, VisitDate = "2026-03-14" }, new VisitRow { Id = 2, PetId = 3, VisitDate = "2025-02-01" } };
        var rows = PetUpcoming.PetRows(Rex, [], meds, visits, Today);
        Assert.Equal(["pet:3:medication:5", "pet:3:checkup"], rows.Select(r => r.ItemId));
        Assert.Equal("2027-03-14", rows[1].Date);
        Assert.Equal("Rex: yearly checkup", rows[1].Title);
    }
}

public class PetScanTests
{
    [Fact]
    public void Transcribes_visit_and_treatments()
    {
        var scan = PetScan.Parse("""{"visitDate":"2026-12-02","reason":"Annual vaccination","cost":"85","currency":"aud","treatments":[{"name":"C5 vaccine","kind":"Vaccine","dateGiven":"2026-12-02","nextDue":"2027-12-02"},{"name":"","kind":"flea"}]}""");
        Assert.Equal("2026-12-02", scan.VisitDate);
        Assert.Equal(85, scan.Cost);
        Assert.Equal("AUD", scan.Currency);
        var t = Assert.Single(scan.Treatments);
        Assert.Equal(("C5 vaccine", "vaccine", "2027-12-02"), (t.Name, t.Kind, t.NextDue));
    }

    [Fact]
    public void Not_a_vet_record_is_a_user_facing_error() =>
        Assert.Throws<UserFacingException>(() => PetScan.Parse("""{"error":"not-vet-record"}"""));
}
