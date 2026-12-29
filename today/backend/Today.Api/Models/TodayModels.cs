namespace Today.Api.Models;

/// <summary>A person's morning-notification choices (one row per user).</summary>
public class BriefingSettings
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public bool Enabled { get; set; }
    /// <summary>Local time of day, "HH:mm".</summary>
    public string SendAt { get; set; } = "07:30";
    /// <summary>IANA (or Windows) zone id the time is in.</summary>
    public string TimeZone { get; set; } = "UTC";
    public bool ShowSummary { get; set; }
    /// <summary>The local date (yyyy-MM-dd) the notification last went out; claimed before sending.</summary>
    public string? LastSentDate { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>The AI summary of one day's briefing, cached so it is written once a day.</summary>
public class BriefingSummary
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string Day { get; set; } = "";
    public string Summary { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// A morning notification waiting to be seen. Atrium's apps have no bridge to
/// the desktop, so the service files it here; the page shows it as a banner the
/// next time Today is open, and as a system notification through the browser's
/// Notification API when the person has allowed that.
/// </summary>
public class TodayNotification
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string Day { get; set; } = "";
    public string Headline { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SeenAt { get; set; }
}
