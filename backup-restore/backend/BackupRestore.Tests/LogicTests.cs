using System.Net;
using System.Net.Sockets;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using BackupRestore.Api.Backup;
using BackupRestore.Api.Services;

namespace BackupRestore.Tests;

public class CryptoTests
{
    private const string Pass = "correct horse battery staple";

    private static byte[] Encrypt(byte[] plain, string pass = Pass)
    {
        using var ms = new MemoryStream();
        using (var enc = BackupCrypto.Encrypt(ms, pass)) enc.Write(plain);
        return ms.ToArray();
    }

    private static async Task<byte[]> DecryptAsync(byte[] file, string pass = Pass)
    {
        using var output = new MemoryStream();
        await BackupCrypto.DecryptAsync(new MemoryStream(file), output, pass);
        return output.ToArray();
    }

    [Fact]
    public async Task Round_trips_across_several_chunks()
    {
        var plain = new byte[(1 << 20) * 2 + 12345];
        new Random(7).NextBytes(plain);
        var file = Encrypt(plain);
        Assert.Equal("ATBACKUP"u8.ToArray(), file[..8]);
        Assert.Equal(plain, await DecryptAsync(file));
    }

    [Fact]
    public async Task Header_carries_version_and_at_least_600k_iterations()
    {
        var file = Encrypt("x"u8.ToArray());
        Assert.Equal(1, (file[8] << 8) | file[9]);
        Assert.Equal(1, file[10]);
        var iterations = (file[11] << 24) | (file[12] << 16) | (file[13] << 8) | file[14];
        Assert.True(iterations >= 600_000);
        Assert.NotNull(await DecryptAsync(file));
    }

    [Fact]
    public async Task Wrong_passphrase_is_told_apart_from_damage()
    {
        var file = Encrypt("secret data"u8.ToArray());
        var ex = await Assert.ThrowsAsync<UserFacingException>(() => DecryptAsync(file, "a different passphrase"));
        Assert.Contains("passphrase is wrong", ex.Message);
    }

    [Fact]
    public async Task A_changed_byte_or_a_cut_file_is_refused()
    {
        var file = Encrypt(new byte[5000]);
        var tampered = (byte[])file.Clone();
        tampered[^30] ^= 1;
        Assert.Contains("damaged", (await Assert.ThrowsAsync<UserFacingException>(() => DecryptAsync(tampered))).Message);
        var cut = file[..^20];
        Assert.Contains("damaged", (await Assert.ThrowsAsync<UserFacingException>(() => DecryptAsync(cut))).Message);
        var header = (byte[])file.Clone();
        header[20] ^= 1; // the salt: the passphrase check no longer matches
        await Assert.ThrowsAsync<UserFacingException>(() => DecryptAsync(header));
    }

    [Fact]
    public async Task Other_files_are_not_backups()
    {
        var ex = await Assert.ThrowsAsync<UserFacingException>(() => DecryptAsync("PK\u0003\u0004 not a backup at all, really not"u8.ToArray()));
        Assert.Contains("not an Atrium backup", ex.Message);
    }
}

public class ScheduleTests
{
    [Fact]
    public void Next_run_is_today_until_it_has_run()
    {
        var now = new DateTime(2026, 12, 29, 1, 30, 0);
        Assert.Equal(new DateTime(2026, 12, 29, 2, 0, 0), ScheduleService.NextRun(now, 2, null));
        Assert.False(ScheduleService.IsDue(now, 2, null));
        Assert.True(ScheduleService.IsDue(now.AddHours(1), 2, null));
        // Ran at 02:00 today: next is tomorrow.
        Assert.Equal(new DateTime(2026, 12, 30, 2, 0, 0), ScheduleService.NextRun(now.AddHours(5), 2, new DateTime(2026, 12, 29, 2, 0, 5)));
        Assert.False(ScheduleService.IsDue(now.AddHours(5), 2, new DateTime(2026, 12, 29, 2, 0, 5)));
        // Last ran yesterday, computer was off at 02:00: it runs once on the next check.
        Assert.True(ScheduleService.IsDue(now.AddHours(8), 2, new DateTime(2026, 12, 28, 2, 0, 0)));
    }

    [Fact]
    public void Prune_keeps_the_newest()
    {
        using var t = new TempRoot();
        var folder = Path.Combine(t.Root, "out");
        Directory.CreateDirectory(folder);
        for (var d = 1; d <= 5; d++) File.WriteAllText(Path.Combine(folder, $"atrium-backup-2026120{d}-020000.atbackup"), "x");
        File.WriteAllText(Path.Combine(folder, "keep-me.txt"), "not a backup");
        var deleted = ScheduleService.Prune(folder, 2);
        Assert.Equal(3, deleted.Count);
        Assert.Equal(new[] { "atrium-backup-20261204-020000.atbackup", "atrium-backup-20261205-020000.atbackup", "keep-me.txt" },
            Directory.GetFiles(folder).Select(Path.GetFileName).Order().ToArray());
    }
}

public class ManifestTests
{
    private static BackupManifest With(params string[] paths) => new()
    {
        Apps = { new BackupAppEntry("notes-app", "Notes", paths.Length, 1, new() { "app.db" }, new()) },
        Files = paths.Select(p => new BackupFileEntry(p, 1, new string('a', 64))).ToList(),
    };

    [Theory]
    [InlineData("apps/notes-app/../money-app/app.db")]
    [InlineData("apps/other-app/app.db")]
    [InlineData("apps/notes-app/sub\\..\\x")]
    [InlineData("apps/notes-app/C:/x")]
    [InlineData("data/notes-app/app.db")]
    [InlineData("apps/notes-app/")]
    public void Unexpected_paths_are_refused(string path)
    {
        Assert.Throws<UserFacingException>(() => RestoreService.ValidateManifest(With(path), long.MaxValue));
    }

    [Fact]
    public void Ordinary_paths_pass_and_the_size_cap_holds()
    {
        RestoreService.ValidateManifest(With("apps/notes-app/app.db", "apps/notes-app/uploads/a b.png"), long.MaxValue);
        Assert.Throws<UserFacingException>(() => RestoreService.ValidateManifest(With("apps/notes-app/app.db", "apps/notes-app/x"), 1));
    }

    [Fact]
    public void This_apps_own_folder_and_newer_formats_are_refused()
    {
        var own = new BackupManifest { Apps = { new BackupAppEntry("backup-restore", "", 0, 0, new(), new()) } };
        Assert.Throws<UserFacingException>(() => RestoreService.ValidateManifest(own, long.MaxValue));
        var newer = With("apps/notes-app/app.db");
        newer.FormatVersion = BackupManifest.CurrentFormat + 1;
        Assert.Contains("newer version", Assert.Throws<UserFacingException>(() => RestoreService.ValidateManifest(newer, long.MaxValue)).Message);
    }
}

public class DataAndActivityTests
{
    private sealed class Env : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "BackupRestore.Api";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static AtriumData Data(TempRoot t, Dictionary<string, string?>? extra = null)
    {
        var settings = new Dictionary<string, string?> { ["APP_DATA_DIR"] = t.Own };
        foreach (var (k, v) in extra ?? new()) settings[k] = v;
        return new AtriumData(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new Env());
    }

    [Fact]
    public void The_data_root_is_the_parent_of_APP_DATA_DIR_and_this_app_is_left_out()
    {
        using var t = new TempRoot();
        Directory.CreateDirectory(Path.Combine(t.Root, "Not_A_Slug"));
        var data = Data(t);
        Assert.Equal(Path.GetFullPath(t.Root), data.DataRoot);
        Assert.Equal(new[] { "money-app", "notes-app" }, data.AppSlugs());
    }

    [Fact]
    public void Ports_come_from_Atrium_then_configuration_then_the_known_list()
    {
        using var t = new TempRoot();
        Assert.Equal(new[] { 5323, 5276 }, Data(t).PortsOf("kitchen-manager"));
        Assert.Equal(new[] { 4000 }, Data(t, new() { ["Apps:Ports:notes-app"] = "4000" }).PortsOf("notes-app"));
        Assert.Equal(new[] { 4100, 4101 }, Data(t, new() { ["ATRIUM_APP_PORTS"] = "{\"notes-app\":[4100,4101]}", ["Apps:Ports:notes-app"] = "4000" }).PortsOf("notes-app"));
        Assert.Empty(Data(t).PortsOf("notes-app"));
    }

    [Fact]
    public async Task A_listening_port_or_an_open_database_means_running()
    {
        using var t = new TempRoot();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var activity = new AppActivity(Data(t, new() { ["Apps:Ports:notes-app"] = port.ToString() }));
        var state = await activity.CheckAsync("notes-app");
        Assert.True(state.Running);
        Assert.Contains(port.ToString(), state.Reason);
        listener.Stop();

        Assert.False((await activity.CheckAsync("money-app")).Running);
        using (new FileStream(Path.Combine(t.App("money-app"), "app.db"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            Assert.True((await activity.CheckAsync("money-app")).Running);
    }

    [Fact]
    public void A_live_database_is_copied_consistently_while_a_writer_has_it_open()
    {
        using var t = new TempRoot();
        var db = Path.Combine(t.App("notes-app"), "app.db");
        using var writer = TempRoot.Open(db);
        TempRoot.Exec(writer, "INSERT INTO Notes (Text) VALUES ('written while open')");
        using var tx = writer.BeginTransaction();
        using (var cmd = writer.CreateCommand()) { cmd.Transaction = tx; cmd.CommandText = "INSERT INTO Notes (Text) VALUES ('not committed')"; cmd.ExecuteNonQuery(); }

        var copy = Path.Combine(t.Root, "copy.db");
        BackupService.SnapshotSqlite(db, copy);
        using var c = TempRoot.Open(copy);
        using var q = c.CreateCommand();
        q.CommandText = "SELECT group_concat(Text, '|') FROM Notes";
        Assert.Equal("first note|second note|written while open", q.ExecuteScalar() as string);
        tx.Rollback();
        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public void Temporary_folders_and_partial_files_are_never_listed()
    {
        using var t = new TempRoot();
        File.WriteAllText(Path.Combine(t.App("money-app"), "half.partial"), "x");
        var files = BackupService.EnumerateAppFiles(t.App("money-app")).Select(f => Path.GetRelativePath(t.App("money-app"), f).Replace('\\', '/')).Order().ToList();
        Assert.Contains("receipts/r1.txt", files);
        Assert.DoesNotContain(files, f => f.StartsWith("tmp/") || f.EndsWith(".partial"));
    }
}
