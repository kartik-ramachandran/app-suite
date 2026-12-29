using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Today.Api.Data;
using Today.Api.Services.Briefing;

namespace Today.Tests;

public sealed class BriefingApiTests : IDisposable
{
    private readonly TodayFactory _factory = new();
    public void Dispose() => _factory.Dispose();

    private static JsonElement Section(JsonElement briefing, string key) =>
        briefing.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("key").GetString() == key);

    private static List<string> Titles(JsonElement section) =>
        section.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("title").GetString()!).ToList();

    private async Task<JsonElement> Briefing(HttpClient client)
    {
        var res = await client.GetAsync("/api/briefing?tz=UTC");
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"{res.StatusCode}: {res.Headers.WwwAuthenticate} {await res.Content.ReadAsStringAsync()}");
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Requires_sign_in()
    {
        var res = await _factory.CreateClient().GetAsync("/api/briefing");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync("/api/briefing/settings")).StatusCode);
    }

    [Fact]
    public async Task Due_joins_bills_warranties_medicines_and_every_apps_upcoming_list()
    {
        var b = await Briefing(_factory.ClientFor(TodayFactory.OwnerEmail, out _));
        var due = Section(b, "due");
        Assert.Equal("ok", due.GetProperty("status").GetString());
        var titles = Titles(due);
        Assert.Equal(["Water", "Ibuprofen", "Power Co", "Rex: vaccination", "Fridge"], titles);   // overdue first, then by date
        Assert.DoesNotContain("Far away", titles);    // beyond 14 days
        Assert.DoesNotContain("Not mine", titles);    // another account's bill
        Assert.Single(titles, t => t == "Power Co");  // also in money-manager's AtriumUpcoming: shown once

        var items = due.GetProperty("items").EnumerateArray().ToList();
        var water = items.Single(i => i.GetProperty("title").GetString() == "Water");
        Assert.Equal("2 days overdue", water.GetProperty("when").GetString());
        Assert.Equal("overdue", water.GetProperty("tone").GetString());
        Assert.Equal("http://localhost:5324/bills", water.GetProperty("url").GetString());
        var power = items.Single(i => i.GetProperty("title").GetString() == "Power Co");
        Assert.Contains("$120.50", power.GetProperty("detail").GetString());
        Assert.Equal("http://localhost:5326/medicine", items.Single(i => i.GetProperty("title").GetString() == "Ibuprofen").GetProperty("url").GetString());
        // An app Today doesn't know the address of: shown, without a link (its bad route can't become one).
        var rex = items.Single(i => i.GetProperty("title").GetString() == "Rex: vaccination");
        Assert.Equal(JsonValueKind.Null, rex.GetProperty("url").ValueKind);
        Assert.Equal("Some New App", rex.GetProperty("appTitle").GetString());
    }

    [Fact]
    public async Task Calendar_followups_plants_people_and_activity()
    {
        var b = await Briefing(_factory.ClientFor(TodayFactory.OwnerEmail, out _));
        Assert.Equal(["Design review"], Titles(Section(b, "calendar")));
        Assert.Equal("http://localhost:5339/calendar", Section(b, "calendar").GetProperty("items")[0].GetProperty("url").GetString());
        Assert.Equal(["Send the deck"], Titles(Section(b, "followups")));
        Assert.Equal(["Monty"], Titles(Section(b, "plants")));
        Assert.Equal(["Ana's birthday", "Catch up with Ben"], Titles(Section(b, "people")));
        Assert.Equal("http://localhost:5356/?id=1", Section(b, "people").GetProperty("items")[0].GetProperty("url").GetString());
        Assert.Equal(["Research run finished"], Titles(Section(b, "activity")));
        Assert.Contains("due", b.GetProperty("headline").GetString());
    }

    [Fact]
    public async Task An_app_that_isnt_set_up_gives_a_note_and_the_page_still_loads()
    {
        Directory.Delete(Path.Combine(_factory.Root, "plant-doctor"), true);
        // Meeting Manager without its follow-ups table: that section notes it, the calendar still works.
        Fixtures.Exec(Fixtures.Db(_factory.Root, "meeting-manager"), "DROP TABLE MeetingFollowUps");
        var b = await Briefing(_factory.ClientFor(TodayFactory.OwnerEmail, out _));
        var plants = Section(b, "plants");
        Assert.Equal("missing", plants.GetProperty("status").GetString());
        Assert.Contains("Plant Doctor isn't set up yet", plants.GetProperty("notes")[0].GetString());
        Assert.Equal("missing", Section(b, "followups").GetProperty("status").GetString());
        Assert.Equal("ok", Section(b, "calendar").GetProperty("status").GetString());
        Assert.Equal("ok", Section(b, "due").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Another_account_sees_none_of_the_owners_data()
    {
        var b = await Briefing(_factory.ClientFor("stranger@example.com", out _));
        Assert.Equal(0, b.GetProperty("total").GetInt32());
        var due = Section(b, "due");
        Assert.Equal("missing", due.GetProperty("status").GetString());
        Assert.Contains(due.GetProperty("notes").EnumerateArray(), n => n.GetString()!.Contains("Money Manager has nothing for you yet"));
        Assert.Equal("missing", Section(b, "people").GetProperty("status").GetString());
        Assert.Empty(Titles(Section(b, "activity")));
    }

    [Fact]
    public async Task Sibling_databases_are_never_written()
    {
        var files = Directory.GetDirectories(_factory.Root).Where(d => !d.EndsWith("today")).Select(d => Path.Combine(d, "app.db")).ToList();
        string Hash(string f) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));
        var before = files.ToDictionary(f => f, Hash);
        await Briefing(_factory.ClientFor(TodayFactory.OwnerEmail, out _));
        foreach (var f in files)
        {
            Assert.Equal(before[f], Hash(f));
            Assert.False(File.Exists(f + "-wal"));
            Assert.False(File.Exists(f + "-journal"));
        }
    }

    [Fact]
    public async Task Summary_without_ai_says_so_and_the_briefing_reports_it()
    {
        var client = _factory.ClientFor(TodayFactory.OwnerEmail, out _);
        var b = await Briefing(client);
        Assert.False(b.GetProperty("aiAvailable").GetBoolean());
        var res = await client.PostAsJsonAsync("/api/briefing/summary", new { tz = "UTC" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ai-unavailable", body.GetProperty("code").GetString());
        Assert.Contains("AI isn't set up", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Settings_are_validated_and_kept_per_user()
    {
        var a = _factory.ClientFor(TodayFactory.OwnerEmail, out _);
        var b = _factory.ClientFor("stranger@example.com", out _);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync("/api/briefing/settings", new { enabled = true, sendAt = "7am", timeZone = "UTC" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync("/api/briefing/settings", new { enabled = true, sendAt = "07:00", timeZone = "Mars/Base" })).StatusCode);
        var ok = await a.PutAsJsonAsync("/api/briefing/settings", new { enabled = true, sendAt = "23:59", timeZone = "UTC", showSummary = true });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var mine = await (await a.GetAsync("/api/briefing/settings")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(mine.GetProperty("enabled").GetBoolean());
        Assert.Equal("23:59", mine.GetProperty("sendAt").GetString());
        var theirs = await (await b.GetAsync("/api/briefing/settings")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(theirs.GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task Morning_notification_is_filed_once_and_only_its_owner_can_dismiss_it()
    {
        var owner = _factory.ClientFor(TodayFactory.OwnerEmail, out var ownerId);
        var other = _factory.ClientFor("stranger@example.com", out _);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.BriefingSettings.Add(new Today.Api.Models.BriefingSettings { UserId = ownerId, Enabled = true, SendAt = "00:00", TimeZone = "UTC" });
            await db.SaveChangesAsync();
        }
        var notifier = _factory.Services.GetRequiredService<MorningNotifier>();
        Assert.Equal(1, await notifier.RunOnceAsync(DateTime.UtcNow));
        Assert.Equal(0, await notifier.RunOnceAsync(DateTime.UtcNow));   // once a day

        Assert.Equal(HttpStatusCode.NoContent, (await other.GetAsync("/api/briefing/notifications/pending")).StatusCode);
        var pending = await (await owner.GetAsync("/api/briefing/notifications/pending")).Content.ReadFromJsonAsync<JsonElement>();
        var id = pending.GetProperty("id").GetInt32();
        Assert.Contains("due", pending.GetProperty("headline").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/briefing/notifications/{id}/seen", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync($"/api/briefing/notifications/{id}/seen", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.GetAsync("/api/briefing/notifications/pending")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync("/api/briefing/notifications/99999/seen", null)).StatusCode);

        using var check = _factory.Services.CreateScope();
        Assert.Equal(1, await check.ServiceProvider.GetRequiredService<AppDbContext>().TodayNotifications.CountAsync());
    }
}
