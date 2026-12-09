namespace InteractionIntel.Api.Models;

/// <summary>
/// A screen recording, camera recording or screenshot made with Signal's
/// recorder (or uploaded). The media file lives on disk next to the app's
/// database (see RecordingStore); this row holds everything about it:
/// the timestamped transcript, the AI read-out, comments and a trim range.
/// </summary>
public class Recording
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string UserId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Notes { get; set; }
    /// <summary>"video" or "screenshot".</summary>
    public string Kind { get; set; } = "video";
    /// <summary>How it was made: screen, screen-camera, camera, upload, screenshot.</summary>
    public string Source { get; set; } = "upload";
    public string FileName { get; set; } = string.Empty;   // inside the recordings folder
    public string ContentType { get; set; } = "video/webm";
    public long SizeBytes { get; set; }
    public double DurationSeconds { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string? PosterFileName { get; set; }
    /// <summary>Non-destructive trim: playback and exports use this range; the original is kept.</summary>
    public double? TrimStart { get; set; }
    public double? TrimEnd { get; set; }
    /// <summary>none | working | ready | failed</summary>
    public string TranscriptStatus { get; set; } = "none";
    public string? TranscriptError { get; set; }
    public string? TranscriptEngine { get; set; }
    /// <summary>[{ start, end, speaker, text }] in seconds.</summary>
    public string SegmentsJson { get; set; } = "[]";
    /// <summary>{ title, summary, chapters[{at,title}], actionItems[], keyMoments[{at,label}], tags[] }</summary>
    public string InsightsJson { get; set; } = "{}";
    /// <summary>[{ id, at, text, createdAt }]</summary>
    public string CommentsJson { get; set; } = "[]";
    public int Views { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
