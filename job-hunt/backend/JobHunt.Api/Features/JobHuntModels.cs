namespace JobHunt.Api.Features;

public static class JobStatuses
{
    public static readonly string[] All = ["saved", "applied", "interviewing", "offer", "rejected", "withdrawn"];
    public static bool IsClosed(string? s) => s is "rejected" or "withdrawn";
}

// ── Requests ──
public sealed class CvInput { public string? Title { get; set; } public string? Body { get; set; } }
public sealed class AdInput { public string? Title { get; set; } public string? Company { get; set; } public string? Url { get; set; } public string? Body { get; set; } }
public sealed class UrlInput { public string? Url { get; set; } }
public sealed class TailorInput { public int CvId { get; set; } public int AdId { get; set; } }
public sealed class StatusInput
{
    public string? Status { get; set; }
    /// <summary>The user's own date (yyyy-MM-dd), so "applied today" is their today, not the server's UTC one.</summary>
    public string? Today { get; set; }
}
public sealed class PracticeInput { public int? CvId { get; set; } public int? AdId { get; set; } }
public sealed class AnswerInput { public int Index { get; set; } public string? Answer { get; set; } }

public sealed class ApplicationInput
{
    public string? Company { get; set; }
    public string? Role { get; set; }
    public string? AdUrl { get; set; }
    public int? AdId { get; set; }
    public string? Status { get; set; }
    public string? AppliedDate { get; set; }
    public string? FollowUpDate { get; set; }
    public string? InterviewDate { get; set; }
    public string? Contacts { get; set; }
    public string? Notes { get; set; }
    public int? CvId { get; set; }
    public int? TailoringId { get; set; }
    /// <summary>The user's own date (yyyy-MM-dd), for stamping the applied date.</summary>
    public string? Today { get; set; }
}

/// <summary>"Today" as the user sees it: their date when it is a real date within a day of UTC, else UTC's.</summary>
public static class UserDay
{
    public static string Today(string? userToday, DateTime? utcNow = null)
    {
        var utc = (utcNow ?? DateTime.UtcNow).Date;
        if (DateTime.TryParseExact(userToday?.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
            && Math.Abs((d - utc).TotalDays) <= 1)
            return d.ToString("yyyy-MM-dd");
        return utc.ToString("yyyy-MM-dd");
    }
}

// ── Rows (raw SQL projections) ──
public sealed class CvRow
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string? SourceName { get; set; }
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
}

public sealed class AdRow
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string? Company { get; set; }
    public string? Url { get; set; }
    public string Body { get; set; } = "";
    public string CreatedAt { get; set; } = "";
}

public sealed class TailoringRow
{
    public int Id { get; set; }
    public int? CvId { get; set; }
    public int? AdId { get; set; }
    public string Title { get; set; } = "";
    public string OriginalText { get; set; } = "";
    public string ResultJson { get; set; } = "{}";
    public string CreatedAt { get; set; } = "";
}

public sealed class ApplicationRow
{
    public int Id { get; set; }
    public string Company { get; set; } = "";
    public string Role { get; set; } = "";
    public string? AdUrl { get; set; }
    public int? AdId { get; set; }
    public string Status { get; set; } = "saved";
    public string? AppliedDate { get; set; }
    public string? FollowUpDate { get; set; }
    public string? InterviewDate { get; set; }
    public string? Contacts { get; set; }
    public string? Notes { get; set; }
    public int? CvId { get; set; }
    public int? TailoringId { get; set; }
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
}

public sealed class PracticeRow
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public string ItemsJson { get; set; } = "[]";
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
}

// ── Model output (LlmJson) ──
public sealed class CvSection { public string Heading { get; set; } = ""; public string Body { get; set; } = ""; }
public sealed class CvChange { public string What { get; set; } = ""; public string Why { get; set; } = ""; }

public sealed class TailorReply
{
    public List<CvSection> Sections { get; set; } = [];
    public List<CvChange> Changes { get; set; } = [];
    public List<string> UnsupportedClaims { get; set; } = [];
    public string CoverLetter { get; set; } = "";
}

public sealed class LocatedFlag
{
    public string Where { get; set; } = "cv";
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
    public string Message { get; set; } = "";
}

/// <summary>What is stored in JobTailorings.ResultJson.</summary>
public sealed class TailoringResult
{
    public List<CvSection> Sections { get; set; } = [];
    public List<CvChange> Changes { get; set; } = [];
    public List<string> UnsupportedClaims { get; set; } = [];
    public string CoverLetter { get; set; } = "";
    public List<LocatedFlag> Flags { get; set; } = [];
}

public sealed class QuestionsReply { public List<PracticeQuestion> Questions { get; set; } = []; }

public sealed class PracticeQuestion
{
    public string Category { get; set; } = "behavioural";
    public string Question { get; set; } = "";
    public string Why { get; set; } = "";
    public List<PracticeAttempt> Attempts { get; set; } = [];
}

public sealed class PracticeAttempt
{
    public string Answer { get; set; } = "";
    public int Words { get; set; }
    public AnswerFeedback Feedback { get; set; } = new();
    public string At { get; set; } = "";
}

public sealed class StarPart { public bool Present { get; set; } public string Note { get; set; } = ""; }

public sealed class AnswerFeedback
{
    public StarPart Situation { get; set; } = new();
    public StarPart Task { get; set; } = new();
    public StarPart Action { get; set; } = new();
    public StarPart Result { get; set; } = new();
    public string Specifics { get; set; } = "";
    public string Length { get; set; } = "";
    public string Relevance { get; set; } = "";
    public string Overall { get; set; } = "";
    public string StrongerAnswer { get; set; } = "";
}
