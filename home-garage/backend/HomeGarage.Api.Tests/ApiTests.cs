using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace HomeGarage.Api.Tests;

[Collection("app")]
public class ApiTests
{
    private readonly AppFactory _app;
    public ApiTests(AppFactory app) => _app = app;

    private List<(string ItemId, string Title, string Date, string Route, string? UserId)> Upcoming()
    {
        using var conn = new SqliteConnection($"Data Source={Path.Combine(_app.DataDir, "app.db")};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var c = conn.CreateCommand();
        c.CommandText = "SELECT ItemId, Title, Date, Route, UserId FROM AtriumUpcoming WHERE Source = 'home-garage' ORDER BY Date";
        using var r = c.ExecuteReader();
        var list = new List<(string, string, string, string, string?)>();
        while (r.Read()) list.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)));
        return list;
    }

    [Fact]
    public async Task Every_endpoint_needs_a_session()
    {
        var anon = _app.CreateClient();
        foreach (var url in new[] { "/api/home-log/vehicles", "/api/home-log/tasks", "/api/home-log/services/1/image" })
            Assert.Contains((await anon.GetAsync(url)).StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
    }

    [Fact]
    public async Task Vehicle_lifecycle_writes_and_clears_its_upcoming_rows()
    {
        var c = await _app.SignedInAsync();
        var created = await (await c.PostAsJsonAsync("/api/home-log/vehicles", new
        {
            make = "Mazda", model = "3", plate = "xyz789", registrationExpiry = "2027-04-01", inspectionExpiry = "2027-02-01",
            serviceEveryMonths = 12, odometer = 42_000,
        })).ReadJsonAsync();
        var id = created.GetProperty("vehicle").GetProperty("id").GetInt32();
        Assert.Equal("XYZ789", created.GetProperty("vehicle").GetProperty("plate").GetString());
        Assert.Equal(42_000, created.GetProperty("vehicle").GetProperty("latestOdometer").GetInt32());

        var rows = Upcoming().Where(r => r.ItemId.StartsWith($"vehicle:{id}:")).ToList();
        Assert.Equal([$"vehicle:{id}:inspection", $"vehicle:{id}:registration"], rows.Select(r => r.ItemId));
        Assert.All(rows, r => Assert.Equal($"/?vehicle={id}", r.Route));

        // A service with a receipt photo adds the next service date.
        var service = await (await c.PostAsJsonAsync($"/api/home-log/vehicles/{id}/services", new
        {
            serviceDate = "2026-11-20", odometer = 43_000, workDone = "Oil and filter", cost = 189.5, currency = "nzd", imageData = Json.Png,
        })).ReadJsonAsync();
        var imageUrl = service.GetProperty("imageUrl").GetString()!;
        Assert.StartsWith($"/home-log/services/{service.GetProperty("id").GetInt32()}/image?v=", imageUrl);
        var img = await c.GetAsync("/api" + imageUrl);
        Assert.Equal("image/png", img.Content.Headers.ContentType?.MediaType);
        Assert.Contains(Upcoming(), r => r.ItemId == $"vehicle:{id}:service" && r.Date == "2027-11-20");

        // Editing a date rewrites the row.
        var put = await c.PutAsJsonAsync($"/api/home-log/vehicles/{id}", new { make = "Mazda", model = "3", registrationExpiry = "2027-05-15", serviceEveryMonths = 12 });
        put.EnsureSuccessStatusCode();
        rows = Upcoming().Where(r => r.ItemId.StartsWith($"vehicle:{id}:")).ToList();
        Assert.Contains(rows, r => r.ItemId == $"vehicle:{id}:registration" && r.Date == "2027-05-15");
        Assert.DoesNotContain(rows, r => r.ItemId == $"vehicle:{id}:inspection");

        // Delete removes the vehicle, its history and its rows.
        (await c.DeleteAsync($"/api/home-log/vehicles/{id}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/home-log/vehicles/{id}")).StatusCode);
        Assert.DoesNotContain(Upcoming(), r => r.ItemId.StartsWith($"vehicle:{id}:"));
    }

    [Fact]
    public async Task Another_users_records_are_404()
    {
        var owner = await _app.SignedInAsync();
        var other = await _app.SignedInAsync();
        var v = await (await owner.PostAsJsonAsync("/api/home-log/vehicles", new { name = "Van" })).ReadJsonAsync();
        var vid = v.GetProperty("vehicle").GetProperty("id").GetInt32();
        var s = await (await owner.PostAsJsonAsync($"/api/home-log/vehicles/{vid}/services", new { serviceDate = "2026-10-01", imageData = Json.Png })).ReadJsonAsync();
        var sid = s.GetProperty("id").GetInt32();
        var t = await (await owner.PostAsJsonAsync("/api/home-log/tasks", new { name = "Clean gutters", everyMonths = 6 })).ReadJsonAsync();
        var tid = t.GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/home-log/vehicles/{vid}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"/api/home-log/vehicles/{vid}", new { name = "Mine now" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/home-log/vehicles/{vid}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/home-log/vehicles/{vid}/odometer", new { odometer = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/home-log/vehicles/{vid}/services", new { serviceDate = "2026-10-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"/api/home-log/services/{sid}", new { serviceDate = "2026-10-02" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/home-log/services/{sid}/image")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/home-log/services/{sid}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"/api/home-log/tasks/{tid}", new { name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/home-log/tasks/{tid}/done", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/home-log/tasks/{tid}")).StatusCode);
        Assert.Empty((await (await other.GetAsync("/api/home-log/vehicles")).ReadJsonAsync()).EnumerateArray());

        // And the owner's things are untouched.
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/home-log/vehicles/{vid}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/home-log/services/{sid}/image")).StatusCode);
    }

    [Fact]
    public async Task Marking_a_task_done_rolls_its_due_date_and_upcoming_row()
    {
        var c = await _app.SignedInAsync();
        var t = await (await c.PostAsJsonAsync("/api/home-log/tasks", new { name = "Test smoke alarms", everyMonths = 1, lastDone = "2026-10-01" })).ReadJsonAsync();
        var id = t.GetProperty("id").GetInt32();
        Assert.Equal("2026-11-01", t.GetProperty("nextDue").GetString());
        Assert.Contains(Upcoming(), r => r.ItemId == $"task:{id}" && r.Date == "2026-11-01");

        var done = await (await c.PostAsJsonAsync($"/api/home-log/tasks/{id}/done", new { doneOn = "2026-12-20" })).ReadJsonAsync();
        Assert.Equal("2027-01-20", done.GetProperty("nextDue").GetString());
        Assert.Contains(Upcoming(), r => r.ItemId == $"task:{id}" && r.Date == "2027-01-20");

        // A late-logged older completion doesn't move it back.
        await (await c.PostAsJsonAsync($"/api/home-log/tasks/{id}/done", new { doneOn = "2026-11-15" })).ReadJsonAsync();
        var list = await (await c.GetAsync("/api/home-log/tasks")).ReadJsonAsync();
        var row = list.EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == id);
        Assert.Equal("2027-01-20", row.GetProperty("nextDue").GetString());
        Assert.Equal(2, row.GetProperty("history").GetArrayLength());

        (await c.DeleteAsync($"/api/home-log/tasks/{id}")).EnsureSuccessStatusCode();
        Assert.DoesNotContain(Upcoming(), r => r.ItemId == $"task:{id}");
    }

    [Fact]
    public async Task Bad_input_is_400_with_a_message()
    {
        var c = await _app.SignedInAsync();
        var res = await c.PostAsJsonAsync("/api/home-log/vehicles", new { registrationExpiry = "2027-01-01" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("name", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        res = await c.PostAsJsonAsync("/api/home-log/vehicles", new { name = "Car", inspectionExpiry = "31/01/2027" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Scan_without_AI_says_so_and_saves_nothing()
    {
        var c = await _app.SignedInAsync();
        var status = await (await c.GetAsync("/api/ai/status")).ReadJsonAsync();
        Assert.False(status.GetProperty("available").GetBoolean());
        Assert.Contains("AI isn't set up", status.GetProperty("message").GetString());
        var res = await c.PostAsJsonAsync("/api/home-log/scan", new { imageData = Json.Png });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains("AI isn't set up", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/home-log/scan", new { imageData = "not a photo" })).StatusCode);
    }

    [Fact]
    public async Task Suggestions_skip_jobs_already_added()
    {
        var c = await _app.SignedInAsync();
        var before = (await (await c.GetAsync("/api/home-log/tasks/suggestions")).ReadJsonAsync()).GetArrayLength();
        await (await c.PostAsJsonAsync("/api/home-log/tasks", new { name = "Clean gutters", everyMonths = 6 })).ReadJsonAsync();
        var after = await (await c.GetAsync("/api/home-log/tasks/suggestions")).ReadJsonAsync();
        Assert.Equal(before - 1, after.GetArrayLength());
        Assert.DoesNotContain(after.EnumerateArray(), s => s.GetProperty("name").GetString() == "Clean gutters");
    }
}
