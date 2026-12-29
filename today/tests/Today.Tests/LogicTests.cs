using Today.Api.Services.Atrium;
using Today.Api.Services.Briefing;

namespace Today.Tests;

public sealed class LogicTests
{
    [Theory]
    [InlineData("/bills", "/bills")]
    [InlineData("/people?id=3", "/people?id=3")]
    [InlineData("https://evil.example/x", null)]
    [InlineData("//evil.example", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("/a\\b", null)]
    [InlineData("/x\"onmouseover=1", null)]
    [InlineData("", null)]
    public void SafePath_only_allows_plain_paths(string route, string? expected) => Assert.Equal(expected, AtriumApps.SafePath(route));

    [Theory]
    [InlineData("money-manager", true)]
    [InlineData("../etc", false)]
    [InlineData("Money", false)]
    [InlineData("a b", false)]
    public void Slugs_are_checked_before_they_become_paths(string slug, bool ok) => Assert.Equal(ok, AtriumApps.IsSlug(slug));

    [Fact]
    public void Unknown_apps_get_a_readable_title() => Assert.Equal("Home Garage", AtriumApps.TitleOf("home-garage"));

    [Theory]
    [InlineData(-3, "3 days overdue")]
    [InlineData(-1, "1 day overdue")]
    [InlineData(0, "today")]
    [InlineData(1, "tomorrow")]
    [InlineData(9, "in 9 days")]
    public void When_reads_naturally(int days, string expected) => Assert.Equal(expected, BriefingService.When(days));

    [Theory]
    [InlineData("2026-12-29", "2026-12-29")]
    [InlineData("2026-12-29T13:00:00", "2026-12-29")]
    [InlineData("2026-12-29 08:00:00.1234567", "2026-12-29")]
    [InlineData("29 Dec 2026", "2026-12-29")]
    public void ParseDay_accepts_the_apps_date_forms(string value, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), BriefingService.ParseDay(value));

    [Fact]
    public void ParseDay_rejects_junk() => Assert.Null(BriefingService.ParseDay("soon"));

    [Fact]
    public void Notification_is_due_once_per_local_day_after_the_time()
    {
        var at = new TimeOnly(7, 30);
        Assert.False(BriefingTime.IsDue(new DateTime(2026, 12, 29, 7, 0, 0), at, null));
        Assert.True(BriefingTime.IsDue(new DateTime(2026, 12, 29, 7, 31, 0), at, null));
        Assert.True(BriefingTime.IsDue(new DateTime(2026, 12, 29, 7, 31, 0), at, "2026-12-28"));
        Assert.False(BriefingTime.IsDue(new DateTime(2026, 12, 29, 9, 0, 0), at, "2026-12-29"));
    }

    [Fact]
    public void Events_fall_on_the_local_day_of_the_zone()
    {
        var auckland = BriefingTime.FindZone("Pacific/Auckland")!;
        var day = new DateOnly(2026, 12, 30);
        // 20:00 UTC on the 29th is 09:00 on the 30th in Auckland (summer, +13).
        Assert.True(BriefingTime.OnDay("2026-12-29T20:00:00Z", "2026-12-29T21:00:00Z", null, false, day, auckland));
        Assert.False(BriefingTime.OnDay("2026-12-29T20:00:00Z", "2026-12-29T21:00:00Z", null, false, day, TimeZoneInfo.Utc));
        Assert.True(BriefingTime.OnDay("2026-12-30", "2026-12-31", null, true, day, TimeZoneInfo.Utc));
        Assert.False(BriefingTime.OnDay("2026-12-31", "2027-01-01", null, true, day, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Headline_counts_what_needs_attention()
    {
        static BriefingSection S(string key, int n, string status = "ok") => new(key, key, status, n, [], []);
        Assert.Equal("Nothing needs you today", BriefingService.Headline(new("2026-12-29", "UTC", [S("due", 0), S("activity", 4)])));
        Assert.Equal("2 due, 1 meeting, 3 plants to water",
            BriefingService.Headline(new("2026-12-29", "UTC", [S("due", 2), S("calendar", 1), S("plants", 3), S("people", 5, "missing")])));
    }

    [Fact]
    public void Briefing_text_for_the_ai_lists_each_readable_section()
    {
        var item = new BriefingItem("Power Co", "bill", "tomorrow", "soon", "money-manager", "Money Manager", null);
        var text = BriefingService.AsText(new("2026-12-29", "UTC", [new("due", "Due and overdue", "ok", 1, [item], []), new("plants", "Plants to water", "missing", 0, [], [])]));
        Assert.Contains("Due and overdue (1):", text);
        Assert.Contains("- Power Co (tomorrow) — bill", text);
        Assert.DoesNotContain("Plants", text);
    }
}
