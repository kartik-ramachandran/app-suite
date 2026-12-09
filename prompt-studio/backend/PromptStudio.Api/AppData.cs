// Where this app keeps the files it saves (uploads, videos, keys).
// Atrium passes APP_DATA_DIR: the app's own folder in Atrium's data folder,
// next to its SQLite database, so it survives updates and "Clear data" reaches
// it. Run on its own, it falls back to the program folder.
internal static class AppData
{
    public static string Root(Microsoft.Extensions.Hosting.IHostEnvironment env)
    {
        var dir = Environment.GetEnvironmentVariable("APP_DATA_DIR");
        return string.IsNullOrWhiteSpace(dir) ? env.ContentRootPath : Directory.CreateDirectory(dir).FullName;
    }
}
