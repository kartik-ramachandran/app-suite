using System.Globalization;
using System.Text.RegularExpressions;

namespace People.Api.Services;

/// <summary>
/// The pure rules of the contact book: how emails and names are matched, when a
/// birthday next falls, and when someone is due a catch-up. No I/O, so every rule
/// is unit-tested directly.
/// </summary>
public static partial class PeopleLogic
{
    public const int MaxEmails = 10, MaxPhones = 10, MaxTags = 20;

    /// <summary>Lower-cased, trimmed, "mailto:" removed; null when it isn't an address.</summary>
    public static string? NormaliseEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var e = email.Trim();
        if (e.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) e = e[7..];
        e = e.Trim().Trim('<', '>').ToLowerInvariant();
        if (e.Length is < 3 or > 254) return null;
        return EmailShape().IsMatch(e) ? e : null;
    }

    /// <summary>The key two names are compared by: whitespace collapsed, case ignored.</summary>
    public static string NameKey(string? name) =>
        string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    /// <summary>Distinct, order-preserving union, compared by <paramref name="key"/>.</summary>
    public static List<string> Union(IEnumerable<string?> first, IEnumerable<string?> second, Func<string, string>? key = null, int max = int.MaxValue)
    {
        key ??= s => s.ToLowerInvariant();
        var seen = new HashSet<string>();
        var result = new List<string>();
        foreach (var raw in first.Concat(second))
        {
            var v = raw?.Trim();
            if (string.IsNullOrEmpty(v) || !seen.Add(key(v))) continue;
            result.Add(v);
            if (result.Count >= max) break;
        }
        return result;
    }

    /// <summary>Digits (and a leading +) only, so "+64 21 555 0101" and "+64215550101" match.</summary>
    public static string PhoneKey(string phone) => new(phone.Where((c, i) => char.IsDigit(c) || (c == '+' && i == 0)).ToArray());

    /// <summary>
    /// The person an incoming contact is the same as: any shared email first,
    /// then an exact (case- and space-insensitive) name. Null when it's new.
    /// </summary>
    public static T? FindMatch<T>(IEnumerable<T> people, Func<T, IEnumerable<string>> emailsOf, Func<T, string> nameOf,
        IEnumerable<string?> emails, string? name) where T : class
    {
        var list = people as IList<T> ?? people.ToList();
        var wanted = emails.Select(NormaliseEmail).OfType<string>().ToHashSet();
        if (wanted.Count > 0)
        {
            var byEmail = list.FirstOrDefault(p => emailsOf(p).Select(NormaliseEmail).Any(e => e != null && wanted.Contains(e)));
            if (byEmail != null) return byEmail;
        }
        var key = NameKey(name);
        return key.Length == 0 ? null : list.FirstOrDefault(p => NameKey(nameOf(p)) == key);
    }

    /// <summary>A birthday as stored: "yyyy-MM-dd", or "MM-dd" when the year isn't known.</summary>
    public readonly record struct Birthday(int? Year, int Month, int Day);

    public static bool TryParseBirthday(string? value, out Birthday birthday)
    {
        birthday = default;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value.Trim();
        if (v.StartsWith("--", StringComparison.Ordinal)) v = v[2..];   // vCard's year-less form
        if (v.Length == 10 && DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            if (d.Year < 1900) return false;
            birthday = new Birthday(d.Year, d.Month, d.Day);
            return true;
        }
        if (v.Length == 5 && v[2] == '-' && int.TryParse(v[..2], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            && int.TryParse(v[3..], NumberStyles.None, CultureInfo.InvariantCulture, out var day)
            && m is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(2024, m))   // 2024: a leap year, so 02-29 is allowed
        {
            birthday = new Birthday(null, m, day);
            return true;
        }
        return false;
    }

    /// <summary>The canonical text to store for a valid birthday.</summary>
    public static string Format(Birthday b) => b.Year is { } y ? $"{y:0000}-{b.Month:00}-{b.Day:00}" : $"{b.Month:00}-{b.Day:00}";

    /// <summary>The birthday's date in <paramref name="year"/>; 29 February falls on the 28th in other years.</summary>
    public static DateOnly InYear(Birthday b, int year) =>
        new(year, b.Month, Math.Min(b.Day, DateTime.DaysInMonth(year, b.Month)));

    /// <summary>The next time the birthday falls, today included.</summary>
    public static DateOnly? NextBirthday(string? birthday, DateOnly today)
    {
        if (!TryParseBirthday(birthday, out var b)) return null;
        var thisYear = InYear(b, today.Year);
        return thisYear >= today ? thisYear : InYear(b, today.Year + 1);
    }

    /// <summary>The age reached on <paramref name="occurrence"/>, when the birth year is known.</summary>
    public static int? TurningAge(string? birthday, DateOnly occurrence) =>
        TryParseBirthday(birthday, out var b) && b.Year is { } y && occurrence.Year > y ? occurrence.Year - y : null;

    /// <summary>
    /// When a catch-up is due: the last contact (or, never contacted, the day the
    /// person was added) plus the chosen interval. Null when no interval is set.
    /// </summary>
    public static DateOnly? ReconnectDue(int? contactEveryDays, DateOnly? lastContact, DateOnly added) =>
        contactEveryDays is > 0 ? (lastContact ?? added).AddDays(contactEveryDays.Value) : null;

    public static DateOnly? Latest(params DateOnly?[] dates)
    {
        DateOnly? best = null;
        foreach (var d in dates) if (d is { } x && (best == null || x > best)) best = x;
        return best;
    }

    /// <summary>The date part of an ISO date or timestamp, or null.</summary>
    public static DateOnly? ParseDay(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length < 10) return null;
        return DateOnly.TryParseExact(value[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    /// <summary>Addresses that are calendars, rooms or robots rather than people.</summary>
    public static bool IsMachineAddress(string email) =>
        email.Contains("resource.calendar.google.com", StringComparison.Ordinal)
        || email.Contains("group.calendar.google.com", StringComparison.Ordinal)
        || email.StartsWith("noreply", StringComparison.Ordinal) || email.StartsWith("no-reply", StringComparison.Ordinal)
        || email.StartsWith("donotreply", StringComparison.Ordinal);

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailShape();
}
