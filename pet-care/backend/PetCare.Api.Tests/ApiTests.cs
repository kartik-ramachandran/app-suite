using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace PetCare.Api.Tests;

[Collection("app")]
public class ApiTests
{
    private readonly AppFactory _app;
    public ApiTests(AppFactory app) => _app = app;

    private List<(string ItemId, string Title, string Date)> Upcoming(int petId)
    {
        using var conn = new SqliteConnection($"Data Source={Path.Combine(_app.DataDir, "app.db")};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var c = conn.CreateCommand();
        c.CommandText = "SELECT ItemId, Title, Date FROM AtriumUpcoming WHERE Source = 'pet-care' AND ItemId LIKE $p ORDER BY Date";
        c.Parameters.AddWithValue("$p", $"pet:{petId}:%");
        using var r = c.ExecuteReader();
        var list = new List<(string, string, string)>();
        while (r.Read()) list.Add((r.GetString(0), r.GetString(1), r.GetString(2)));
        return list;
    }

    private static async Task<int> NewPet(HttpClient c, string name = "Rex") =>
        (await (await c.PostAsJsonAsync("/api/pets", new { name, species = "Dog", birthDate = "2022-05-01", imageData = Json.Png })).ReadJsonAsync())
            .GetProperty("pet").GetProperty("id").GetInt32();

    [Fact]
    public async Task Every_endpoint_needs_a_session()
    {
        var anon = _app.CreateClient();
        foreach (var url in new[] { "/api/pets", "/api/pets/1", "/api/pets/1/image", "/api/pets/visits/1/image" })
            Assert.Contains((await anon.GetAsync(url)).StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
    }

    [Fact]
    public async Task Care_records_feed_the_upcoming_list()
    {
        var c = await _app.SignedInAsync();
        var pet = await NewPet(c);
        Assert.Empty(Upcoming(pet));

        var t = await (await c.PostAsJsonAsync($"/api/pets/{pet}/treatments", new { kind = "vaccine", name = "Rabies vaccine", dateGiven = "2026-12-01", intervalValue = 1, intervalUnit = "years" })).ReadJsonAsync();
        Assert.Equal("2027-12-01", t.GetProperty("nextDue").GetString());
        var med = await (await c.PostAsJsonAsync($"/api/pets/{pet}/medications", new { name = "Antibiotics", dose = "1 tablet", schedule = "twice-daily", startDate = "2026-12-20", endDate = "2099-01-05" })).ReadJsonAsync();
        var visit = await (await c.PostAsJsonAsync($"/api/pets/{pet}/visits", new { visitDate = "2026-06-10", reason = "Limp", imageData = Json.Png })).ReadJsonAsync();

        var rows = Upcoming(pet);
        Assert.Equal(["2027-06-10", "2027-12-01", "2099-01-05"], rows.Select(r => r.Date));
        Assert.Contains(rows, r => r.ItemId == $"pet:{pet}:checkup" && r.Title == "Rex: yearly checkup");
        Assert.Contains(rows, r => r.ItemId == $"pet:{pet}:medication:{med.GetProperty("id").GetInt32()}");

        // Visit photo is served to the owner.
        var img = await c.GetAsync("/api" + visit.GetProperty("imageUrl").GetString());
        Assert.Equal("image/png", img.Content.Headers.ContentType?.MediaType);

        // A dose is logged; the detail shows it.
        (await c.PostAsJsonAsync($"/api/pets/medications/{med.GetProperty("id").GetInt32()}/doses", new { givenAt = "2026-12-28T08:00" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/api/pets/medications/{med.GetProperty("id").GetInt32()}/doses", new { givenAt = "yesterday" })).StatusCode);
        var detail = await (await c.GetAsync($"/api/pets/{pet}")).ReadJsonAsync();
        Assert.Equal(1, detail.GetProperty("medications")[0].GetProperty("doses").GetArrayLength());

        // Editing the treatment moves its row; deleting the visit removes the checkup.
        (await c.PutAsJsonAsync($"/api/pets/treatments/{t.GetProperty("id").GetInt32()}", new { kind = "vaccine", name = "Rabies vaccine", dateGiven = "2026-12-01", nextDue = "2029-12-01" })).EnsureSuccessStatusCode();
        (await c.DeleteAsync($"/api/pets/visits/{visit.GetProperty("id").GetInt32()}")).EnsureSuccessStatusCode();
        rows = Upcoming(pet);
        Assert.Contains(rows, r => r.Date == "2029-12-01");
        Assert.DoesNotContain(rows, r => r.ItemId == $"pet:{pet}:checkup");

        // Deleting the pet clears everything.
        (await c.DeleteAsync($"/api/pets/{pet}")).EnsureSuccessStatusCode();
        Assert.Empty(Upcoming(pet));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/pets/{pet}")).StatusCode);
    }

    [Fact]
    public async Task Another_users_records_are_404()
    {
        var owner = await _app.SignedInAsync();
        var other = await _app.SignedInAsync();
        var pet = await NewPet(owner, "Milo");
        var tid = (await (await owner.PostAsJsonAsync($"/api/pets/{pet}/treatments", new { name = "Worming", dateGiven = "2026-12-01" })).ReadJsonAsync()).GetProperty("id").GetInt32();
        var vid = (await (await owner.PostAsJsonAsync($"/api/pets/{pet}/visits", new { visitDate = "2026-12-01", imageData = Json.Png })).ReadJsonAsync()).GetProperty("id").GetInt32();
        var mid = (await (await owner.PostAsJsonAsync($"/api/pets/{pet}/medications", new { name = "Drops", schedule = "daily" })).ReadJsonAsync()).GetProperty("id").GetInt32();
        var did = (await (await owner.PostAsJsonAsync($"/api/pets/medications/{mid}/doses", new { givenAt = "2026-12-28T08:00" })).ReadJsonAsync()).GetProperty("id").GetInt32();
        var wid = (await (await owner.PostAsJsonAsync($"/api/pets/{pet}/weights", new { weight = 12.4, unit = "kg" })).ReadJsonAsync()).GetProperty("id").GetInt32();

        var checks = new (string Method, string Url, object? Body)[]
        {
            ("GET", $"/api/pets/{pet}", null), ("PUT", $"/api/pets/{pet}", new { name = "Taken" }), ("GET", $"/api/pets/{pet}/image", null),
            ("POST", $"/api/pets/{pet}/treatments", new { name = "X", dateGiven = "2026-12-01" }),
            ("PUT", $"/api/pets/treatments/{tid}", new { name = "X", dateGiven = "2026-12-01" }), ("DELETE", $"/api/pets/treatments/{tid}", null),
            ("POST", $"/api/pets/{pet}/visits", new { visitDate = "2026-12-01" }), ("PUT", $"/api/pets/visits/{vid}", new { visitDate = "2026-12-01" }),
            ("GET", $"/api/pets/visits/{vid}/image", null), ("DELETE", $"/api/pets/visits/{vid}", null),
            ("POST", $"/api/pets/{pet}/medications", new { name = "X", schedule = "daily" }), ("PUT", $"/api/pets/medications/{mid}", new { name = "X", schedule = "daily" }),
            ("POST", $"/api/pets/medications/{mid}/doses", new { givenAt = "2026-12-28T09:00" }), ("DELETE", $"/api/pets/doses/{did}", null),
            ("DELETE", $"/api/pets/medications/{mid}", null), ("POST", $"/api/pets/{pet}/weights", new { weight = 1 }), ("DELETE", $"/api/pets/weights/{wid}", null),
            ("DELETE", $"/api/pets/{pet}", null),
        };
        foreach (var (method, url, body) in checks)
        {
            var req = new HttpRequestMessage(new HttpMethod(method), url) { Content = body is null ? null : JsonContent.Create(body) };
            Assert.True((await other.SendAsync(req)).StatusCode == HttpStatusCode.NotFound, $"{method} {url}");
        }
        Assert.Empty((await (await other.GetAsync("/api/pets")).ReadJsonAsync()).EnumerateArray());
        var mine = await (await owner.GetAsync($"/api/pets/{pet}")).ReadJsonAsync();
        Assert.Equal(1, mine.GetProperty("treatments").GetArrayLength());
        Assert.Equal(1, mine.GetProperty("weights").GetArrayLength());
    }

    [Fact]
    public async Task Validation_and_no_AI()
    {
        var c = await _app.SignedInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/pets", new { name = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/pets", new { name = "Future", birthDate = "2999-01-01" })).StatusCode);
        var pet = await NewPet(c);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/api/pets/{pet}/medications", new { name = "X", schedule = "custom" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/api/pets/{pet}/weights", new { weight = -1 })).StatusCode);
        var status = await (await c.GetAsync("/api/ai/status")).ReadJsonAsync();
        Assert.False(status.GetProperty("available").GetBoolean());
        Assert.Contains("AI isn't set up", status.GetProperty("message").GetString());
        var scan = await c.PostAsJsonAsync("/api/pets/scan", new { imageData = Json.Png });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, scan.StatusCode);
        Assert.Contains("AI isn't set up", (await scan.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }
}
