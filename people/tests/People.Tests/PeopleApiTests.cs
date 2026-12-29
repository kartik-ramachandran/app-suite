using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using People.Api.Services;

namespace People.Tests;

public sealed class PeopleApiTests : IDisposable
{
    private readonly PeopleFactory _factory = new();
    public void Dispose() => _factory.Dispose();

    private static async Task<JsonElement> Json(HttpResponseMessage res, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == expected, $"{res.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<int> Create(HttpClient c, object person) =>
        (await Json(await c.PostAsJsonAsync("/api/people", person))).GetProperty("id").GetInt32();

    private static async Task<List<JsonElement>> List(HttpClient c) =>
        (await Json(await c.GetAsync("/api/people?tz=UTC"))).GetProperty("items").EnumerateArray().ToList();

    [Fact]
    public async Task Requires_sign_in()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync("/api/people")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().PostAsJsonAsync("/api/people/import/vcard", new { text = "x" })).StatusCode);
    }

    [Fact]
    public async Task Create_edit_log_and_delete_a_person()
    {
        var c = _factory.ClientFor("me@example.com", out _);
        var id = await Create(c, new { name = "  Ana Lopez ", emails = new[] { "ANA@Example.com" }, phones = new[] { "+64 21 555 0101" }, tags = new[] { "Family" }, birthday = "02-29", contactEveryDays = 30 });
        var person = (await List(c)).Single();
        Assert.Equal("Ana Lopez", person.GetProperty("name").GetString());
        Assert.Equal("ana@example.com", person.GetProperty("emails")[0].GetString());
        Assert.Equal("family", person.GetProperty("tags")[0].GetString());

        var updated = await Json(await c.PutAsJsonAsync($"/api/people/{id}", new { name = "Ana María Lopez", emails = new[] { "ana@example.com" }, company = "Acme" }));
        Assert.Equal("Acme", updated.GetProperty("company").GetString());

        await Json(await c.PostAsJsonAsync($"/api/people/{id}/interactions?tz=UTC", new { kind = "call", date = PeopleFactory.Day(-2), note = "Caught up" }));
        var detail = await Json(await c.GetAsync($"/api/people/{id}?tz=UTC"));
        Assert.Equal(PeopleFactory.Day(-2), detail.GetProperty("person").GetProperty("lastContactedAt").GetString());
        var entry = detail.GetProperty("timeline").EnumerateArray().Single(t => t.GetProperty("type").GetString() == "interaction");
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/people/{id}/interactions/{entry.GetProperty("id").GetInt32()}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/people/{id}")).StatusCode);
        Assert.Empty(await List(c));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/people/{id}")).StatusCode);
    }

    [Theory]
    [InlineData("""{"name":""}""", "Give the person a name.")]
    [InlineData("""{"name":"A","emails":["not-an-email"]}""", "isn't an email address")]
    [InlineData("""{"name":"A","birthday":"14/02/1990"}""", "Birthday must be")]
    [InlineData("""{"name":"A","contactEveryDays":0}""", "between 1 and 3650")]
    public async Task Bad_input_is_a_400_with_a_reason(string body, string reason)
    {
        var c = _factory.ClientFor("me@example.com", out _);
        var res = await c.PostAsync("/api/people", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        Assert.Contains(reason, (await Json(res, HttpStatusCode.BadRequest)).GetProperty("message").GetString());
    }

    [Fact]
    public async Task Another_users_people_are_a_404_everywhere()
    {
        var mine = _factory.ClientFor("me@example.com", out _);
        var theirs = _factory.ClientFor("them@example.com", out _);
        var id = await Create(mine, new { name = "Private Person" });
        var other = await Create(theirs, new { name = "Their Person" });

        Assert.DoesNotContain(await List(theirs), p => p.GetProperty("id").GetInt32() == id);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.GetAsync($"/api/people/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.PutAsJsonAsync($"/api/people/{id}", new { name = "Hijacked" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.DeleteAsync($"/api/people/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.PostAsJsonAsync($"/api/people/{id}/interactions", new { kind = "call" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.PostAsJsonAsync($"/api/people/{other}/merge", new { ids = new[] { id } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.PostAsJsonAsync($"/api/people/{id}/merge", new { ids = new[] { other } })).StatusCode);
        // Still there, unchanged.
        Assert.Equal("Private Person", (await Json(await mine.GetAsync($"/api/people/{id}"))).GetProperty("person").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Merge_folds_duplicates_and_moves_their_conversations()
    {
        var c = _factory.ClientFor("me@example.com", out _);
        var keep = await Create(c, new { name = "Ana Lopez", emails = new[] { "ana@example.com" } });
        var dup = await Create(c, new { name = "Ana L", emails = new[] { "ana@work.example" }, phones = new[] { "021 555" }, company = "Acme", tags = new[] { "work" } });
        await Json(await c.PostAsJsonAsync($"/api/people/{dup}/interactions", new { kind = "met" }));
        var merged = await Json(await c.PostAsJsonAsync($"/api/people/{keep}/merge", new { ids = new[] { dup } }));
        Assert.Equal(["ana@example.com", "ana@work.example"], merged.GetProperty("emails").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("Acme", merged.GetProperty("company").GetString());
        Assert.Single(await List(c));
        var timeline = (await Json(await c.GetAsync($"/api/people/{keep}"))).GetProperty("timeline");
        Assert.Single(timeline.EnumerateArray(), t => t.GetProperty("type").GetString() == "interaction");
    }

    [Fact]
    public async Task Imports_from_life_manager_and_meetings_dedupe_by_email_then_name()
    {
        var c = _factory.ClientFor(PeopleFactory.OwnerEmail, out _);
        var life = await Json(await c.PostAsync("/api/people/import/life-manager", null));
        Assert.Equal(2, life.GetProperty("created").GetInt32());   // Ana, Ben; someone else's row isn't read

        var meetings = await Json(await c.PostAsync("/api/people/import/meetings?tz=UTC", null));
        // Ana (by name, gains her email), Cara and Dev created; the owner and the room skipped.
        Assert.Equal(2, meetings.GetProperty("created").GetInt32());
        Assert.Equal(1, meetings.GetProperty("linked").GetInt32());

        var people = await List(c);
        Assert.Equal(["Ana Lopez", "Ben Okafor", "Cara Diaz", "Dev Patel"], people.Select(p => p.GetProperty("name").GetString()));
        var ana = people[0];
        Assert.Equal("ana@example.com", ana.GetProperty("emails")[0].GetString());
        Assert.Equal(PeopleFactory.Day(-3), ana.GetProperty("lastContactedAt").GetString());   // the meeting is newer than Life Manager's date
        Assert.Contains("family", ana.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(PeopleFactory.Day(-10), people[2].GetProperty("lastContactedAt").GetString());   // past meeting only, not the future one

        // Again: nothing new.
        var again = await Json(await c.PostAsync("/api/people/import/meetings?tz=UTC", null));
        Assert.Equal(0, again.GetProperty("created").GetInt32());
        var detail = await Json(await c.GetAsync($"/api/people/{ana.GetProperty("id").GetInt32()}"));
        var meeting = detail.GetProperty("timeline").EnumerateArray().Single(t => t.GetProperty("type").GetString() == "meeting");
        Assert.Equal("Planning", meeting.GetProperty("title").GetString());
        Assert.Equal("http://localhost:5339/calendar", meeting.GetProperty("url").GetString());
    }

    [Fact]
    public async Task Imports_say_when_the_other_app_isnt_set_up()
    {
        Directory.Delete(Path.Combine(_factory.Root, "life-manager"), true);
        Fixtures.Exec(Fixtures.Db(_factory.Root, "meeting-manager"), "DROP TABLE CalendarEvents", "DROP TABLE MeetingWorkspaces");
        var c = _factory.ClientFor(PeopleFactory.OwnerEmail, out _);
        Assert.Contains("Life Manager isn't set up", (await Json(await c.PostAsync("/api/people/import/life-manager", null))).GetProperty("note").GetString());
        Assert.Contains("Meeting Manager isn't set up", (await Json(await c.PostAsync("/api/people/import/meetings", null))).GetProperty("note").GetString());
        // A signed-in person without an account there gets the same answer, never the owner's data.
        var stranger = _factory.ClientFor("stranger@example.com", out _);
        Assert.Equal(0, (await Json(await stranger.PostAsync("/api/people/import/meetings", null))).GetProperty("created").GetInt32());
        Assert.Empty(await List(c));
    }

    [Fact]
    public async Task Pasted_vcards_are_added_once()
    {
        var c = _factory.ClientFor("me@example.com", out _);
        const string text = "BEGIN:VCARD\r\nVERSION:3.0\r\nFN:Ana Lopez\r\nEMAIL;TYPE=INTERNET:ana@example.com\r\nTEL;TYPE=CELL:+64 21 555 0101\r\nORG:Acme;Sales\r\nBDAY:1986-02-14\r\nEND:VCARD\r\n" +
                            "BEGIN:VCARD\r\nVERSION:4.0\r\nN:Okafor;Ben;;;\r\nEND:VCARD\r\nBEGIN:VCARD\r\nVERSION:3.0\r\nEND:VCARD\r\n";
        var first = await Json(await c.PostAsJsonAsync("/api/people/import/vcard", new { text }));
        Assert.Equal(2, first.GetProperty("created").GetInt32());
        var again = await Json(await c.PostAsJsonAsync("/api/people/import/vcard", new { text }));
        Assert.Equal(0, again.GetProperty("created").GetInt32());
        Assert.Equal(2, again.GetProperty("linked").GetInt32());
        var ana = (await List(c)).Single(p => p.GetProperty("name").GetString() == "Ana Lopez");
        Assert.Equal("1986-02-14", ana.GetProperty("birthday").GetString());
        Assert.Equal("Acme", ana.GetProperty("company").GetString());
        Assert.Equal("vcard", ana.GetProperty("source").GetString());
        var none = await Json(await c.PostAsJsonAsync("/api/people/import/vcard", new { text = "hello" }));
        Assert.Contains("No contacts found", none.GetProperty("note").GetString());
    }

    [Fact]
    public async Task Card_photo_scan_needs_ai_and_a_real_image()
    {
        var c = _factory.ClientFor("me@example.com", out _);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/people/scan", new { imageData = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/people/scan", new { imageData = "data:text/html;base64,PGI+" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/people/scan", new { imageData = new string('A', CardScan.MaxImageChars + 1) })).StatusCode);
        var res = await c.PostAsJsonAsync("/api/people/scan", new { imageData = "data:image/png;base64,iVBORw0KGgo=" });
        Assert.Contains("AI isn't set up", (await Json(res, HttpStatusCode.ServiceUnavailable)).GetProperty("message").GetString());
        Assert.False((await Json(await c.GetAsync("/api/people"))).GetProperty("scanAvailable").GetBoolean());

        // Saving the checked card links to an existing person by email.
        var id = await Create(c, new { name = "Ana Lopez", emails = new[] { "ana@example.com" } });
        var saved = await Json(await c.PostAsJsonAsync("/api/people/from-card", new { name = "Ana M. Lopez", email = "ANA@example.com", title = "Director", website = "acme.example" }));
        Assert.Equal("linked", saved.GetProperty("status").GetString());
        Assert.Equal(id, saved.GetProperty("person").GetProperty("id").GetInt32());
        Assert.Equal("Director", saved.GetProperty("person").GetProperty("role").GetString());
    }

    [Fact]
    public async Task The_owners_catchups_and_birthdays_are_published_to_atrium_upcoming()
    {
        var c = _factory.ClientFor(PeopleFactory.OwnerEmail, out _);
        var soon = DateOnly.FromDateTime(DateTime.Now).AddDays(3);
        var id = await Create(c, new { name = "Ana", birthday = $"1986-{soon:MM-dd}", contactEveryDays = 7, lastContactedAt = PeopleFactory.Day(-30) });
        var rows = _factory.UpcomingRows();
        Assert.Equal([$"{id}:birthday", $"{id}:reconnect"], rows.Select(r => r.ItemId));
        var bday = rows[0];
        Assert.Equal("Ana's birthday", bday.Title);
        Assert.Equal(soon.ToString("yyyy-MM-dd"), bday.Date);
        Assert.Equal($"/?id={id}", bday.Route);
        Assert.Equal(PeopleFactory.Day(-23), rows[1].Date);

        // Changing the person rewrites the rows; removing them removes them.
        await Json(await c.PutAsJsonAsync($"/api/people/{id}", new { name = "Ana" }));
        Assert.Empty(_factory.UpcomingRows());
        await Json(await c.PutAsJsonAsync($"/api/people/{id}", new { name = "Ana", contactEveryDays = 10 }));
        Assert.Single(_factory.UpcomingRows());
        await c.DeleteAsync($"/api/people/{id}");
        Assert.Empty(_factory.UpcomingRows());

        // The refresher rebuilds them without any edit.
        await Create(c, new { name = "Ben", birthday = "01-01" });
        using (var scope = _factory.Services.CreateScope())
            await ActivatorUtilities.CreateInstance<UpcomingRefresher>(scope.ServiceProvider).RunOnceAsync();
        Assert.Single(_factory.UpcomingRows());
    }

    [Fact]
    public async Task Other_accounts_never_write_the_shared_list_and_siblings_are_never_written()
    {
        var files = new[] { "life-manager", "meeting-manager" }.Select(s => Fixtures.Db(_factory.Root, s)).ToList();
        string Hash(string f) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));
        var before = files.ToDictionary(f => f, Hash);

        var stranger = _factory.ClientFor("stranger@example.com", out _);
        await Create(stranger, new { name = "Zed", birthday = "01-01", contactEveryDays = 1 });
        Assert.Empty(_factory.UpcomingRows());

        var owner = _factory.ClientFor(PeopleFactory.OwnerEmail, out _);
        await owner.PostAsync("/api/people/import/life-manager", null);
        await owner.PostAsync("/api/people/import/meetings", null);
        await owner.GetAsync("/api/people");
        foreach (var f in files)
        {
            Assert.Equal(before[f], Hash(f));
            Assert.False(File.Exists(f + "-wal"));
        }
    }
}
