namespace MeetingManager.Api.Services;

/// <summary>
/// Where this install keeps durable local state (generated keys, etc.).
///
/// Resolution: <c>Data:Directory</c> if set; otherwise the directory holding
/// the SQLite database (in the Docker image that is the /app/data volume);
/// otherwise &lt;content root&gt;/App_Data. Never inside wwwroot, which is served
/// to the internet.
/// </summary>
public static class DataPaths
{
    public static string DataDirectory(IConfiguration config, IHostEnvironment env)
    {
        var dir = config["Data:Directory"];
        if (string.IsNullOrWhiteSpace(dir))
            dir = SqliteDirectory(config, AppData.Root(env));
        if (string.IsNullOrWhiteSpace(dir))
            dir = Path.Combine(AppData.Root(env), "App_Data");

        dir = Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(AppData.Root(env), dir));

        var webRoot = Path.GetFullPath(Path.Combine(AppData.Root(env), "wwwroot"));
        if (env is IWebHostEnvironment web && !string.IsNullOrEmpty(web.WebRootPath))
            webRoot = Path.GetFullPath(web.WebRootPath);
        if (IsUnder(dir, webRoot))
            dir = Path.Combine(AppData.Root(env), "App_Data");

        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>The directory of the configured SQLite file, or null when using PostgreSQL / in-memory.</summary>
    public static string? SqliteDirectory(IConfiguration config, string contentRoot)
    {
        if (config.GetValue<bool>("UsePostgreSQL")) return null;
        var cs = config.GetConnectionString("DefaultConnection") ?? "Data Source=meetingmanager.db";
        foreach (var part in cs.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split('=', 2, StringSplitOptions.TrimEntries);
            if (kv.Length != 2) continue;
            if (!kv[0].Equals("Data Source", StringComparison.OrdinalIgnoreCase)
                && !kv[0].Equals("DataSource", StringComparison.OrdinalIgnoreCase)
                && !kv[0].Equals("Filename", StringComparison.OrdinalIgnoreCase)) continue;
            var file = kv[1].Trim('"');
            if (file.Length == 0 || file.Equals(":memory:", StringComparison.OrdinalIgnoreCase)) return null;
            var full = Path.IsPathRooted(file) ? file : Path.Combine(contentRoot, file);
            return Path.GetDirectoryName(Path.GetFullPath(full));
        }
        return null;
    }

    private static bool IsUnder(string path, string root)
    {
        var p = Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar;
        var r = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        return p.StartsWith(r, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}
