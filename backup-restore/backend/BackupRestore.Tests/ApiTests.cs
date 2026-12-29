using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace BackupRestore.Tests;

public class ApiTests
{
    private const string Pass = "a long enough passphrase";

    private static async Task<JsonElement> Json(HttpResponseMessage res)
    {
        var text = await res.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<byte[]> BackupAsync(HttpClient c, params string[] apps)
    {
        var res = await c.PostAsJsonAsync("/api/backup", new { passphrase = Pass, apps });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("atrium-backup-", res.Content.Headers.ContentDisposition?.FileName);
        return await res.Content.ReadAsByteArrayAsync();
    }

    private static async Task<HttpResponseMessage> StageAsync(HttpClient c, byte[] file, string passphrase = Pass)
    {
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(file);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(part, "file", "backup.atbackup");
        form.Add(new StringContent(passphrase), "passphrase");
        return await c.PostAsync("/api/restore/stage", form);
    }

    [Fact]
    public async Task Every_endpoint_needs_a_session()
    {
        using var f = new AppFactory();
        var anon = f.CreateClient();
        foreach (var url in new[] { "/api/backup/overview", "/api/backup/history", "/api/backup/schedule", "/api/restore/stage", "/api/restore/rollbacks" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/backup", new { passphrase = Pass })).StatusCode);
    }

    [Fact]
    public async Task Overview_lists_every_app_folder_but_this_one()
    {
        using var f = new AppFactory();
        var c = await f.SignedInAsync();
        var o = await Json(await c.GetAsync("/api/backup/overview"));
        Assert.True(o.GetProperty("dataRootFound").GetBoolean());
        var slugs = o.GetProperty("apps").EnumerateArray().Select(a => a.GetProperty("slug").GetString()).ToList();
        Assert.Equal(new[] { "money-app", "notes-app" }, slugs);
        Assert.All(o.GetProperty("apps").EnumerateArray(), a => Assert.Equal(JsonValueKind.Null, a.GetProperty("lastBackupAt").ValueKind));
        Assert.False(o.GetProperty("schedule").GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task A_short_passphrase_or_an_unknown_app_is_refused()
    {
        using var f = new AppFactory();
        var c = await f.SignedInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/backup", new { passphrase = "short" })).StatusCode);
        var res = await c.PostAsJsonAsync("/api/backup", new { passphrase = Pass, apps = new[] { "../etc" } });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("no app data", (await Json(res)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Backup_then_restore_puts_the_data_back_and_keeps_a_rollback_that_can_be_undone()
    {
        using var f = new AppFactory();
        var c = await f.SignedInAsync();
        var file = await BackupAsync(c);
        Assert.Equal("ATBACKUP"u8.ToArray(), file[..8]);

        var overview = await Json(await c.GetAsync("/api/backup/overview"));
        // Times go out as UTC ("…Z") so the page shows them in local time correctly.
        Assert.All(overview.GetProperty("apps").EnumerateArray(), a => Assert.EndsWith("Z", a.GetProperty("lastBackupAt").GetString()));

        // Change both apps after the backup.
        using (var conn = TempRoot.Open(Path.Combine(f.Data.App("notes-app"), "app.db"))) TempRoot.Exec(conn, "DELETE FROM Notes");
        File.Delete(Path.Combine(f.Data.App("notes-app"), "uploads", "photo.bin"));
        File.WriteAllText(Path.Combine(f.Data.App("money-app"), "receipts", "r1.txt"), "changed");
        SqliteConnection.ClearAllPools();

        var staged = await StageAsync(c, file);
        Assert.Equal(HttpStatusCode.OK, staged.StatusCode);
        var stage = await Json(staged);
        var apps = stage.GetProperty("apps").EnumerateArray().ToList();
        Assert.Equal(2, apps.Count);
        Assert.All(apps, a => Assert.False(a.GetProperty("running").GetBoolean()));
        Assert.Contains(stage.GetProperty("notes").EnumerateArray(), n => n.GetString()!.Contains("AI keys again"));
        var id = stage.GetProperty("id").GetString();

        // Without the confirmation word nothing happens.
        var noConfirm = await c.PostAsJsonAsync("/api/restore/apply", new { stageId = id, apps = new[] { "notes-app" } });
        Assert.Equal(HttpStatusCode.BadRequest, noConfirm.StatusCode);
        Assert.Empty(f.Data.Rows("notes-app", "Notes"));

        // Restore only notes-app.
        var applied = await c.PostAsJsonAsync("/api/restore/apply", new { stageId = id, apps = new[] { "notes-app" }, confirm = "REPLACE" });
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        Assert.True((await Json(applied)).GetProperty("results")[0].GetProperty("restored").GetBoolean());
        Assert.Equal(new[] { "first note", "second note" }, f.Data.Rows("notes-app", "Notes"));
        Assert.Equal(5000, new FileInfo(Path.Combine(f.Data.App("notes-app"), "uploads", "photo.bin")).Length);
        Assert.Equal("changed", File.ReadAllText(Path.Combine(f.Data.App("money-app"), "receipts", "r1.txt")));

        // The previous (emptied) notes are kept; putting them back undoes the restore.
        var rollbacks = await Json(await c.GetAsync("/api/restore/rollbacks"));
        var rb = rollbacks.EnumerateArray().Single();
        Assert.Equal("notes-app", rb.GetProperty("apps")[0].GetString());
        var undo = await c.PostAsJsonAsync($"/api/restore/rollbacks/{rb.GetProperty("name").GetString()}/undo", new { confirm = "REPLACE" });
        Assert.Equal(HttpStatusCode.OK, undo.StatusCode);
        Assert.Empty(f.Data.Rows("notes-app", "Notes"));
        SqliteConnection.ClearAllPools();
        // The undo itself kept the restored copy as a new rollback, which can be deleted.
        var after = (await Json(await c.GetAsync("/api/restore/rollbacks"))).EnumerateArray().ToList();
        Assert.Single(after);
        Assert.Equal(HttpStatusCode.OK, (await c.DeleteAsync($"/api/restore/rollbacks/{after[0].GetProperty("name").GetString()}")).StatusCode);
        Assert.Empty((await Json(await c.GetAsync("/api/restore/rollbacks"))).EnumerateArray());
    }

    [Fact]
    public async Task A_running_app_is_not_replaced()
    {
        using var f = new AppFactory();
        var c = await f.SignedInAsync();
        var file = await BackupAsync(c, "money-app");
        var stage = await Json(await StageAsync(c, file));
        var id = stage.GetProperty("id").GetString();

        using (new FileStream(Path.Combine(f.Data.App("money-app"), "app.db"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            var res = await c.PostAsJsonAsync("/api/restore/apply", new { stageId = id, apps = new[] { "money-app" }, confirm = "REPLACE" });
            Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
            var body = await Json(res);
            Assert.Contains("Stop Money App in Atrium first", body.GetProperty("error").GetString());
            Assert.Equal("money-app", body.GetProperty("running")[0].GetProperty("slug").GetString());
        }
        Assert.Empty((await Json(await c.GetAsync("/api/restore/rollbacks"))).EnumerateArray());
        // The staged restore is still waiting and goes through once the app is stopped.
        var ok = await c.PostAsJsonAsync("/api/restore/apply", new { stageId = id, apps = new[] { "money-app" }, confirm = "REPLACE" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.GetAsync("/api/restore/stage")).StatusCode);
    }

    [Fact]
    public async Task Wrong_passphrase_damage_and_other_files_are_refused_with_plain_messages()
    {
        using var f = new AppFactory();
        var c = await f.SignedInAsync();
        var file = await BackupAsync(c, "notes-app");

        var wrong = await StageAsync(c, file, "not the passphrase at all");
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal("The passphrase is wrong for this backup.", (await Json(wrong)).GetProperty("error").GetString());

        var damaged = (byte[])file.Clone();
        damaged[damaged.Length / 2] ^= 0x40;
        var bad = await StageAsync(c, damaged);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("damaged", (await Json(bad)).GetProperty("error").GetString());

        var other = await StageAsync(c, "just some text that is long enough to have a header"u8.ToArray());
        Assert.Equal("This is not an Atrium backup file.", (await Json(other)).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await c.GetAsync("/api/restore/stage")).StatusCode);
        Assert.False(Directory.Exists(Path.Combine(f.Data.Own, "restore-staging")) && Directory.EnumerateDirectories(Path.Combine(f.Data.Own, "restore-staging")).Any());
    }

    [Fact]
    public async Task Scheduled_backups_are_off_by_default_refuse_the_data_folder_and_keep_N()
    {
        using var f = new AppFactory();
        var c = await f.SignedInAsync();
        var inside = await c.PutAsJsonAsync("/api/backup/schedule", new { enabled = true, folder = Path.Combine(f.Data.Root, "backups"), hour = 2, retentionCount = 2, passphrase = Pass });
        Assert.Equal(HttpStatusCode.BadRequest, inside.StatusCode);
        Assert.Contains("outside Atrium's data folder", (await Json(inside)).GetProperty("error").GetString());

        var relative = await c.PutAsJsonAsync("/api/backup/schedule", new { enabled = true, folder = "backups", hour = 2, retentionCount = 2, passphrase = Pass });
        Assert.Equal(HttpStatusCode.BadRequest, relative.StatusCode);

        var folder = Path.Combine(Path.GetTempPath(), "br-tests-out-" + Guid.NewGuid().ToString("N"));
        try
        {
            var saved = await c.PutAsJsonAsync("/api/backup/schedule", new { enabled = true, folder, hour = 3, retentionCount = 2, passphrase = Pass });
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var s = await Json(saved);
            Assert.True(s.GetProperty("enabled").GetBoolean());
            Assert.True(s.GetProperty("passphraseSet").GetBoolean());
            Assert.False(s.TryGetProperty("passphrase", out _));

            for (var i = 0; i < 3; i++)
            {
                var run = await c.PostAsync("/api/backup/schedule/run", null);
                Assert.Equal(HttpStatusCode.OK, run.StatusCode);
                await Task.Delay(1100); // file names are per second
            }
            var files = (await Json(await c.GetAsync("/api/backup/schedule/files"))).EnumerateArray().ToList();
            Assert.Equal(2, files.Count);

            // A scheduled file can be checked for a restore straight from the folder.
            var staged = await c.PostAsJsonAsync("/api/restore/stage-from-folder", new { name = files[0].GetProperty("name").GetString(), passphrase = Pass });
            Assert.Equal(HttpStatusCode.OK, staged.StatusCode);
            var traversal = await c.PostAsJsonAsync("/api/restore/stage-from-folder", new { name = "..\\..\\x.atbackup", passphrase = Pass });
            Assert.Equal(HttpStatusCode.BadRequest, traversal.StatusCode);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
