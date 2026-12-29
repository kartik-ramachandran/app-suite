// Where this app keeps its files, and where the other Atrium apps keep theirs.
// Atrium passes APP_DATA_DIR: this app's own folder in Atrium's data folder,
// next to its SQLite database (app.db). Every app's folder sits side by side,
// so the parent of APP_DATA_DIR holds them all. Run on its own, the files go in
// the program folder and there are no sibling apps.
namespace ContractExplainer.Api;

internal static class AppData
{
    public static string Root(Microsoft.Extensions.Hosting.IHostEnvironment env)
    {
        var dir = Environment.GetEnvironmentVariable("APP_DATA_DIR");
        return string.IsNullOrWhiteSpace(dir) ? env.ContentRootPath : Directory.CreateDirectory(dir).FullName;
    }

    /// <summary>The folder holding every Atrium app's data folder, or null when this app isn't run by Atrium.</summary>
    public static string? SiblingsRoot()
    {
        var own = Environment.GetEnvironmentVariable("APP_DATA_DIR");
        if (string.IsNullOrWhiteSpace(own)) return null;
        return Directory.GetParent(Path.GetFullPath(own).TrimEnd('\\', '/'))?.FullName;
    }

    /// <summary>Path of another Atrium app's database (it may not exist).</summary>
    public static string? SiblingDatabase(string slug)
    {
        if (slug.Length == 0 || slug.Any(c => !(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))) return null;
        var root = SiblingsRoot();
        return root is null ? null : Path.Combine(root, slug, "app.db");
    }
}
