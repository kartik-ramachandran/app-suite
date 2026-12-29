using System.Globalization;
using JobHunt.Api.Services;

namespace JobHunt.Api.Features;

/// <summary>Follow-up and interview dates of open applications, written to the shared AtriumUpcoming table.</summary>
public sealed class JobUpcoming
{
    public const string Source = "job-hunt";
    private readonly AtriumUpcoming _upcoming;
    public JobUpcoming(AtriumUpcoming upcoming) => _upcoming = upcoming;

    /// <summary>The dated items for one application (none once it is closed).</summary>
    public static List<UpcomingItem> Items(ApplicationRow a)
    {
        var list = new List<UpcomingItem>();
        if (JobStatuses.IsClosed(a.Status)) return list;
        var what = $"{a.Role} at {a.Company}";
        if (Valid(a.InterviewDate) is { } interview)
            list.Add(new UpcomingItem($"Interview: {what}", a.Contacts is { Length: > 0 } c ? Trim(c) : null, interview, "/applications"));
        if (Valid(a.FollowUpDate) is { } follow && a.Status != "offer")
            list.Add(new UpcomingItem($"Follow up: {what}", $"status: {a.Status}", follow, "/applications"));
        return list;
    }

    public Task WriteAsync(ApplicationRow a, CancellationToken ct = default) =>
        _upcoming.ReplaceAsync(Source, a.Id.ToString(CultureInfo.InvariantCulture), Items(a), ct);

    public Task RemoveAsync(int id, CancellationToken ct = default) =>
        _upcoming.ReplaceAsync(Source, id.ToString(CultureInfo.InvariantCulture), [], ct);

    private static string Trim(string s) => s.Length > 80 ? s[..80] + "…" : s;

    private static string? Valid(string? s) =>
        DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? s : null;
}
