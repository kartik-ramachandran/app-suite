// Where this app keeps its database and files. Atrium passes APP_DATA_DIR: the
// app's own folder in Atrium's data folder (every app's folder sits side by side,
// named by its slug). Run on its own, it falls back to the program folder.
internal static class AppData
{
    public static string Root(Microsoft.Extensions.Hosting.IHostEnvironment env)
    {
        var dir = Environment.GetEnvironmentVariable("APP_DATA_DIR");
        return string.IsNullOrWhiteSpace(dir) ? env.ContentRootPath : Directory.CreateDirectory(dir).FullName;
    }

    /// <summary>The folder holding every Atrium app's data folder, or null when this app isn't run by Atrium.</summary>
    public static string? SuiteRoot()
    {
        var own = Environment.GetEnvironmentVariable("APP_DATA_DIR");
        if (string.IsNullOrWhiteSpace(own)) return null;
        return Directory.GetParent(Path.GetFullPath(own).TrimEnd('\\', '/'))?.FullName;
    }
}
