namespace BackupRestore.Api.Models;

/// <summary>One backup made: downloaded from the page or written by the schedule.</summary>
public class BackupRun
{
    public long Id { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>"download" or "scheduled".</summary>
    public string Kind { get; set; } = "download";
    public string? FileName { get; set; }
    public long SizeBytes { get; set; }
    /// <summary>"ok" or "failed".</summary>
    public string Status { get; set; } = "ok";
    /// <summary>A message written for the user (never exception text).</summary>
    public string? Error { get; set; }
    /// <summary>The app slugs in the backup, comma-separated.</summary>
    public string Apps { get; set; } = "";
}

/// <summary>The scheduled daily backup (one row, Id 1). Off until turned on.</summary>
public class ScheduleSettings
{
    public int Id { get; set; } = 1;
    public bool Enabled { get; set; }
    public string? Folder { get; set; }
    /// <summary>Hour of the day, on this computer's clock (0–23).</summary>
    public int Hour { get; set; } = 2;
    public int RetentionCount { get; set; } = 7;
    /// <summary>The passphrase, encrypted with ASP.NET Data Protection (keys under this app's data folder, DPAPI on Windows).</summary>
    public string? ProtectedPassphrase { get; set; }
    /// <summary>Empty = every app.</summary>
    public string Apps { get; set; } = "";
    public DateTime? LastRunAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
