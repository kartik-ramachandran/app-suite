using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BackupRestore.Api.Backup;

/// <summary>
/// manifest.json at the root of the backup zip. The zip holds
/// apps/&lt;slug&gt;/… for every app in <see cref="Apps"/>: its databases (copied with
/// SQLite's online backup) and its files, each listed in <see cref="Files"/> with
/// its size and SHA-256.
/// </summary>
public sealed class BackupManifest
{
    /// <summary>Version of the zip layout (separate from the envelope version in the file header).</summary>
    public const int CurrentFormat = 1;

    public int FormatVersion { get; set; } = CurrentFormat;
    public string Producer { get; set; } = "Atrium Backup & Restore";
    public string AppVersion { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string MachineName { get; set; } = "";
    public List<BackupAppEntry> Apps { get; set; } = new();
    public List<string> Notes { get; set; } = new();
    public List<BackupFileEntry> Files { get; set; } = new();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string CurrentAppVersion()
    {
        var asm = typeof(BackupManifest).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info)) return info.Split('+')[0];
        return asm.GetName().Version?.ToString(3) ?? "1.0.0";
    }
}

/// <summary>One app in a backup. <see cref="Databases"/> are paths relative to the app folder.</summary>
public sealed record BackupAppEntry(string Slug, string Title, int FileCount, long Bytes, List<string> Databases, List<string> Skipped);

public sealed record BackupFileEntry(string Path, long Size, string Sha256);
