using HomeGarage.Api.Features;
using HomeGarage.Api.Services;

namespace HomeGarage.Api.Tests;

public class ScheduleTests
{
    private static readonly DateTime Today = new(2026, 12, 29);

    [Fact]
    public void AddMonths_clamps_to_the_end_of_a_shorter_month()
    {
        Assert.Equal(new DateTime(2027, 2, 28), HomeLogSchedule.AddMonths(new DateTime(2027, 1, 31), 1));
        Assert.Equal(new DateTime(2029, 2, 28), HomeLogSchedule.AddMonths(new DateTime(2028, 2, 29), 12));
    }

    [Fact]
    public void Task_next_due_rolls_on_from_last_done_or_uses_the_fallback()
    {
        Assert.Equal(new DateTime(2027, 6, 1), HomeLogSchedule.NextDue(new DateTime(2026, 12, 1), 6));
        Assert.Equal(Today, HomeLogSchedule.NextDue(null, 6, Today));
        Assert.Null(HomeLogSchedule.NextDue(new DateTime(2026, 12, 1), null));
    }

    [Fact]
    public void Service_is_due_by_time_when_distance_is_unknown()
    {
        var next = HomeLogSchedule.ComputeNextService(new DateTime(2026, 6, 1), 50_000, 12, 15_000, [], Today);
        Assert.Equal(new DateTime(2027, 6, 1), next.DueDate);
        Assert.Equal("time", next.By);
        Assert.Equal(65_000, next.DueOdometer);
    }

    [Fact]
    public void Service_is_due_by_distance_when_driving_reaches_it_first()
    {
        // 100 km a day: 15,000 km after 50,000 is reached in 150 days from the last reading.
        var readings = new[] { new OdometerPoint(new DateTime(2026, 6, 1), 50_000), new OdometerPoint(new DateTime(2026, 7, 1), 53_000) };
        var next = HomeLogSchedule.ComputeNextService(new DateTime(2026, 6, 1), 50_000, 12, 15_000, readings, new DateTime(2026, 7, 2));
        Assert.Equal("distance", next.By);
        Assert.True(next.DistanceDateEstimated);
        Assert.Equal(new DateTime(2026, 7, 1).AddDays(120), next.DueDate);
    }

    [Fact]
    public void Service_already_past_the_distance_is_due_today()
    {
        var readings = new[] { new OdometerPoint(new DateTime(2026, 12, 1), 70_000) };
        var next = HomeLogSchedule.ComputeNextService(new DateTime(2026, 6, 1), 50_000, 12, 15_000, readings, Today);
        Assert.Equal(Today, next.DueDate);
        Assert.Equal("distance", next.By);
    }

    [Fact]
    public void Daily_rate_needs_two_weeks_of_history()
    {
        Assert.Null(HomeLogSchedule.DailyRate([new(new DateTime(2026, 1, 1), 100), new(new DateTime(2026, 1, 5), 500)]));
        Assert.Equal(10, HomeLogSchedule.DailyRate([new(new DateTime(2026, 1, 1), 100), new(new DateTime(2026, 1, 21), 300)]));
    }
}

public class UpcomingRowTests
{
    private static readonly DateTime Today = new(2026, 12, 29);

    [Fact]
    public void Vehicle_rows_cover_each_dated_obligation_soonest_first()
    {
        var v = new VehicleRow { Id = 7, Make = "Toyota", Model = "Corolla", Plate = "ABC123", RegistrationExpiry = "2027-03-01", InspectionExpiry = "2027-01-15", InsuranceRenewal = "2027-08-01", Insurer = "AA", ServiceEveryMonths = 12 };
        var services = new[] { new ServiceRecordRow { Id = 1, VehicleId = 7, ServiceDate = "2026-05-10", Odometer = 40_000 } };
        var rows = HomeLogUpcoming.VehicleRows(v, services, [], Today);
        Assert.Equal(["vehicle:7:inspection", "vehicle:7:registration", "vehicle:7:service", "vehicle:7:insurance"], rows.Select(r => r.ItemId));
        Assert.Equal("Toyota Corolla: registration", rows[1].Title);
        Assert.Equal("Registration renewal · ABC123", rows[1].Detail);
        Assert.Equal("2027-05-10", rows[2].Date);
        Assert.All(rows, r => Assert.Equal("/?vehicle=7", r.Route));
    }

    [Fact]
    public void Task_rows_only_when_there_is_a_due_date()
    {
        Assert.Empty(HomeLogUpcoming.TaskRows(new MaintenanceTaskRow { Id = 1, Name = "Gutters" }));
        var row = Assert.Single(HomeLogUpcoming.TaskRows(new MaintenanceTaskRow { Id = 2, Name = "Gutters", EveryMonths = 6, NextDue = "2027-04-01" }));
        Assert.Equal(("task:2", "Every 6 months", "/?tab=home"), (row.ItemId, row.Detail, row.Route));
    }
}

public class ScanTests
{
    [Fact]
    public void Reads_a_fenced_reply_and_cleans_its_values()
    {
        var scan = HomeLogScan.Parse("Here you go:\n```json\n{\"documentType\":\"Inspection\",\"plate\":\"abc123\",\"year\":\"2019\",\"inspectionExpiry\":\"2027-02-30\",\"registrationExpiry\":\"2027-03-01\",\"cost\":\"$120.50\",\"currency\":\"nzd\"}\n```");
        Assert.Equal("inspection", scan.DocumentType);
        Assert.Equal("ABC123", scan.Plate);
        Assert.Equal(2019, scan.Year);
        Assert.Null(scan.InspectionExpiry); // not a real date
        Assert.Equal("2027-03-01", scan.RegistrationExpiry);
        Assert.Equal(120.5, scan.Cost);
        Assert.Equal("NZD", scan.Currency);
    }

    [Fact]
    public void Not_a_document_is_a_user_facing_error()
    {
        Assert.Throws<UserFacingException>(() => HomeLogScan.Parse("{\"error\":\"not-document\"}"));
        Assert.Throws<UserFacingException>(() => HomeLogScan.Parse("I can't read that"));
    }

    [Fact]
    public void Stored_photos_decode_only_from_base64_data_uris()
    {
        Assert.True(StoredImages.TryDecode(Json.Png, out var bytes, out var mime));
        Assert.Equal("image/png", mime);
        Assert.NotEmpty(bytes);
        Assert.False(StoredImages.TryDecode("https://example.test/x.png", out _, out _));
        Assert.False(StoredImages.TryDecode("data:image/png;base64,@@@", out _, out _));
        Assert.Null(StoredImages.Url("/x", 0));
        Assert.Equal("/x?v=12", StoredImages.Url("/x", 12));
    }
}
