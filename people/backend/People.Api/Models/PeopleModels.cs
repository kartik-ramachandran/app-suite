using System.Text.Json;

namespace People.Api.Models;

/// <summary>A person in the contact book (table "People"). Lists are JSON arrays; dates are yyyy-MM-dd text.</summary>
public class Person
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string Name { get; set; } = "";
    public string EmailsJson { get; set; } = "[]";
    public string PhonesJson { get; set; } = "[]";
    public string? Company { get; set; }
    public string? Role { get; set; }
    public string? Notes { get; set; }
    public string TagsJson { get; set; } = "[]";
    /// <summary>"yyyy-MM-dd", or "MM-dd" when the year isn't known.</summary>
    public string? Birthday { get; set; }
    public int? ContactEveryDays { get; set; }
    public string? LastContactedAt { get; set; }
    /// <summary>Where the person came from: manual, vcard, card-scan, life-manager, meetings.</summary>
    public string Source { get; set; } = "manual";
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";

    public List<string> Emails => Json.List(EmailsJson);
    public List<string> Phones => Json.List(PhonesJson);
    public List<string> Tags => Json.List(TagsJson);
}

/// <summary>A logged conversation with a person.</summary>
public class PersonInteraction
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public int PersonId { get; set; }
    public string Date { get; set; } = "";
    public string Kind { get; set; } = "other";
    public string? Note { get; set; }
    public string CreatedAt { get; set; } = "";
}

/// <summary>
/// The suite's shared list of dated items (table "AtriumUpcoming", read by
/// Today). People keeps a catch-up row ("&lt;id&gt;:reconnect") and a birthday row
/// ("&lt;id&gt;:birthday") for each person who has one, for Atrium's owner account.
/// </summary>
public class AtriumUpcomingEntry
{
    public int Id { get; set; }
    public string Source { get; set; } = "people";
    public string ItemId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Detail { get; set; }
    /// <summary>yyyy-MM-dd.</summary>
    public string Date { get; set; } = "";
    public string Route { get; set; } = "/";
    public string UpdatedAt { get; set; } = "";
}

/// <summary>Create or edit a person.</summary>
public sealed class PersonInput
{
    public string? Name { get; set; }
    public List<string>? Emails { get; set; }
    public List<string>? Phones { get; set; }
    public string? Company { get; set; }
    public string? Role { get; set; }
    public string? Notes { get; set; }
    public List<string>? Tags { get; set; }
    public string? Birthday { get; set; }
    public int? ContactEveryDays { get; set; }
    public string? LastContactedAt { get; set; }
}

public sealed class InteractionInput
{
    public string? Date { get; set; }
    public string? Kind { get; set; }
    public string? Note { get; set; }
}

/// <summary>The fields read off a business card (photo scan) or a vCard.</summary>
public sealed class CardContactInput
{
    public string? Name { get; set; }
    public string? Title { get; set; }
    public string? Company { get; set; }
    public string? Phone { get; set; }
    public string? Mobile { get; set; }
    public string? Email { get; set; }
    public string? Website { get; set; }
    public string? Address { get; set; }
    public string? Birthday { get; set; }
    public string? Note { get; set; }
}

public sealed class MergeInput { public List<int>? Ids { get; set; } }

public sealed class VCardInput { public string? Text { get; set; } }

public sealed class ScanInput
{
    /// <summary>The photo as a data URI or raw base64 (JPEG, PNG or WebP).</summary>
    public string? ImageData { get; set; }
}

public sealed record ImportResult(int Created, int Linked, int Skipped, string? Note = null);

/// <summary>A person as the page shows them, with the nudges worked out.</summary>
public sealed record PersonView(
    int Id, string Name, List<string> Emails, List<string> Phones, string? Company, string? Role, string? Notes,
    List<string> Tags, string? Birthday, int? ContactEveryDays, string? LastContactedAt, string Source,
    string CreatedAt, string UpdatedAt,
    bool ReconnectDue, string? ReconnectDueDate, string? NextBirthday, int? DaysToBirthday, int? TurningAge);

public sealed record TimelineEntry(string Type, int? Id, string Date, string Kind, string Title, string? Note, string? Url);

public static class Json
{
    public static List<string> List(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<string>>(json) ?? []; }
        catch (JsonException) { return []; }
    }

    public static string Of(IEnumerable<string> items) => JsonSerializer.Serialize(items);
}
