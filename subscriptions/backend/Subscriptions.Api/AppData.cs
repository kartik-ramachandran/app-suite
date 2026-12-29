namespace Subscriptions.Api;

/// <summary>
/// Where this app keeps its files. Atrium passes APP_DATA_DIR: the app's own
/// folder in Atrium's data folder, next to its SQLite database (app.db). Every
/// app's folder sits side by side, so the parent folder holds them all.
/// Run on its own, it falls back to the program folder.
/// </summary>
public static class AppData
{
    public static string Root(IConfiguration config, IHostEnvironment env)
    {
        var dir = config["APP_DATA_DIR"];
        return string.IsNullOrWhiteSpace(dir) ? env.ContentRootPath : Directory.CreateDirectory(dir).FullName;
    }

    /// <summary>The folder holding every Atrium app's data folder, or null when Atrium didn't start this app.</summary>
    public static string? SiblingsRoot(IConfiguration config)
    {
        var dir = config["APP_DATA_DIR"];
        if (string.IsNullOrWhiteSpace(dir)) return null;
        return Directory.GetParent(Path.GetFullPath(dir).TrimEnd('\\', '/'))?.FullName;
    }

    /// <summary>This app's own slug (its data folder's name), or null.</summary>
    public static string? OwnSlug(IConfiguration config)
    {
        var dir = config["APP_DATA_DIR"];
        return string.IsNullOrWhiteSpace(dir) ? null : Path.GetFileName(Path.GetFullPath(dir).TrimEnd('\\', '/'));
    }
}
