using System.Globalization;
using Microsoft.EntityFrameworkCore;
using People.Api.Data;
using People.Api.Middleware;
using People.Api.Models;
using People.Api.Services.Atrium;

namespace People.Api.Services;

/// <summary>
/// The contact book's storage, imports and nudges. Every method takes the
/// signed-in user's id and every query is scoped to it; a row of someone else's
/// is indistinguishable from a missing one.
/// </summary>
public sealed class PeopleService
{
    public static readonly string[] Kinds = ["met", "call", "message", "email", "other"];
    public const int MaxPeople = 5000;

    private readonly AppDbContext _db;
    private readonly SiblingSources _siblings;
    private readonly AppLinks _links;
    private readonly ILogger<PeopleService> _logger;

    public PeopleService(AppDbContext db, SiblingSources siblings, AppLinks links, ILogger<PeopleService> logger)
    {
        _db = db; _siblings = siblings; _links = links; _logger = logger;
    }

    private static string Now() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task<string> EmailOf(string userId, CancellationToken ct) =>
        await _db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(ct) ?? "";

    // ── Reads ────────────────────────────────────────────────────────────────

    public Task<List<Person>> AllAsync(string userId, CancellationToken ct = default) =>
        _db.Persons.Where(p => p.UserId == userId).OrderBy(p => p.Name).Take(MaxPeople).ToListAsync(ct);

    public Task<Person?> GetAsync(string userId, int id, CancellationToken ct = default) =>
        _db.Persons.FirstOrDefaultAsync(p => p.UserId == userId && p.Id == id, ct);

    /// <summary>Everyone, with last contact folded in from meetings, and their nudges.</summary>
    public async Task<List<PersonView>> ViewsAsync(string userId, DateOnly today, CancellationToken ct = default)
    {
        var people = await _db.Persons.AsNoTracking().Where(p => p.UserId == userId).OrderBy(p => p.Name).Take(MaxPeople).ToListAsync(ct);
        if (people.Count == 0) return [];
        var lastMet = LastMeetingByEmail(await MeetingsAsync(userId, ct), today);
        return people.Select(p => View(p, today, lastMet)).ToList();
    }

    public static PersonView View(Person p, DateOnly today, IReadOnlyDictionary<string, DateOnly>? lastMet = null)
    {
        DateOnly? met = null;
        if (lastMet != null)
            foreach (var e in p.Emails.Select(PeopleLogic.NormaliseEmail).OfType<string>())
                if (lastMet.TryGetValue(e, out var d)) met = PeopleLogic.Latest(met, d);
        var last = PeopleLogic.Latest(PeopleLogic.ParseDay(p.LastContactedAt), met);
        var added = PeopleLogic.ParseDay(p.CreatedAt) ?? today;
        var dueDate = PeopleLogic.ReconnectDue(p.ContactEveryDays, last, added);
        var next = PeopleLogic.NextBirthday(p.Birthday, today);
        return new PersonView(p.Id, p.Name, p.Emails, p.Phones, p.Company, p.Role, p.Notes, p.Tags, p.Birthday,
            p.ContactEveryDays, last is { } l ? Day(l) : null, p.Source, p.CreatedAt, p.UpdatedAt,
            dueDate is { } dd && dd <= today, dueDate is { } d2 ? Day(d2) : null,
            next is { } n ? Day(n) : null, next is { } n2 ? n2.DayNumber - today.DayNumber : null,
            next is { } n3 ? PeopleLogic.TurningAge(p.Birthday, n3) : null);
    }

    public async Task<PersonView?> ViewAsync(string userId, int id, DateOnly today, CancellationToken ct = default)
    {
        var p = await _db.Persons.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id, ct);
        return p == null ? null : View(p, today, LastMeetingByEmail(await MeetingsAsync(userId, ct), today));
    }

    // ── Writes ───────────────────────────────────────────────────────────────

    /// <summary>Checks and tidies input; throws ArgumentException with a message fit for the user.</summary>
    public static PersonInput Clean(PersonInput input)
    {
        var name = input.Name?.Trim() ?? "";
        if (name.Length == 0) throw new ArgumentException("Give the person a name.");
        if (name.Length > 200) throw new ArgumentException("That name is too long (200 characters at most).");
        var emails = input.Emails ?? [];
        if (emails.Count > PeopleLogic.MaxEmails) throw new ArgumentException($"Up to {PeopleLogic.MaxEmails} email addresses.");
        var cleanEmails = new List<string>();
        foreach (var e in emails.Where(e => !string.IsNullOrWhiteSpace(e)))
            cleanEmails.Add(PeopleLogic.NormaliseEmail(e) ?? throw new ArgumentException($"\"{Trunc(e, 60)}\" isn't an email address."));
        var phones = (input.Phones ?? []).Select(p => p?.Trim() ?? "").Where(p => p.Length > 0).ToList();
        if (phones.Count > PeopleLogic.MaxPhones || phones.Any(p => p.Length > 50)) throw new ArgumentException("Too many or too long phone numbers.");
        var tags = (input.Tags ?? []).Select(t => t?.Trim().ToLowerInvariant() ?? "").Where(t => t.Length > 0).ToList();
        if (tags.Count > PeopleLogic.MaxTags || tags.Any(t => t.Length > 40)) throw new ArgumentException($"Up to {PeopleLogic.MaxTags} tags of 40 characters.");
        if ((input.Company?.Length ?? 0) > 200 || (input.Role?.Length ?? 0) > 200) throw new ArgumentException("Company and role are 200 characters at most.");
        if ((input.Notes?.Length ?? 0) > 4000) throw new ArgumentException("Notes are 4,000 characters at most.");
        string? birthday = null;
        if (!string.IsNullOrWhiteSpace(input.Birthday))
        {
            if (!PeopleLogic.TryParseBirthday(input.Birthday, out var b)) throw new ArgumentException("Birthday must be yyyy-MM-dd, or MM-dd without the year.");
            birthday = PeopleLogic.Format(b);
        }
        if (input.ContactEveryDays is { } every && every is < 1 or > 3650) throw new ArgumentException("Catch-up interval must be between 1 and 3650 days.");
        string? last = null;
        if (!string.IsNullOrWhiteSpace(input.LastContactedAt))
            last = PeopleLogic.ParseDay(input.LastContactedAt) is { } d ? Day(d) : throw new ArgumentException("Last contacted must be a date (yyyy-MM-dd).");

        return new PersonInput
        {
            Name = name, Emails = PeopleLogic.Union(cleanEmails, []), Phones = PeopleLogic.Union(phones, [], PeopleLogic.PhoneKey),
            Company = Blank(input.Company), Role = Blank(input.Role), Notes = Blank(input.Notes),
            Tags = PeopleLogic.Union(tags, []), Birthday = birthday, ContactEveryDays = input.ContactEveryDays, LastContactedAt = last,
        };
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    private static void Apply(Person p, PersonInput clean)
    {
        p.Name = clean.Name!;
        p.EmailsJson = Json.Of(clean.Emails ?? []);
        p.PhonesJson = Json.Of(clean.Phones ?? []);
        p.Company = clean.Company; p.Role = clean.Role; p.Notes = clean.Notes;
        p.TagsJson = Json.Of(clean.Tags ?? []);
        p.Birthday = clean.Birthday; p.ContactEveryDays = clean.ContactEveryDays; p.LastContactedAt = clean.LastContactedAt;
    }

    public async Task<Person> CreateAsync(string userId, PersonInput clean, string source, CancellationToken ct = default, bool sync = true)
    {
        if (await _db.Persons.CountAsync(p => p.UserId == userId, ct) >= MaxPeople)
            throw new ArgumentException($"The contact book holds up to {MaxPeople:N0} people.");
        var now = Now();
        var p = new Person { UserId = userId, Source = source, CreatedAt = now, UpdatedAt = now };
        Apply(p, clean);
        _db.Persons.Add(p);
        await _db.SaveChangesAsync(ct);
        if (sync) await SyncUpcomingAsync(userId, ct);
        return p;
    }

    public async Task<Person?> UpdateAsync(string userId, int id, PersonInput clean, CancellationToken ct = default)
    {
        var p = await GetAsync(userId, id, ct);
        if (p == null) return null;
        Apply(p, clean);
        p.UpdatedAt = Now();
        await _db.SaveChangesAsync(ct);
        await SyncUpcomingAsync(userId, ct);
        return p;
    }

    public async Task<bool> DeleteAsync(string userId, int id, CancellationToken ct = default)
    {
        var n = await _db.Persons.Where(p => p.Id == id && p.UserId == userId).ExecuteDeleteAsync(ct);
        if (n == 0) return false;
        await _db.Interactions.Where(i => i.PersonId == id && i.UserId == userId).ExecuteDeleteAsync(ct);
        await SyncUpcomingAsync(userId, ct);
        return true;
    }

    // ── Interactions and timeline ────────────────────────────────────────────

    public async Task<PersonInteraction?> AddInteractionAsync(string userId, int personId, InteractionInput input, DateOnly today, CancellationToken ct = default)
    {
        var kind = (input.Kind ?? "other").Trim().ToLowerInvariant();
        if (!Kinds.Contains(kind)) throw new ArgumentException("Kind must be met, call, message, email or other.");
        var date = string.IsNullOrWhiteSpace(input.Date) ? today : PeopleLogic.ParseDay(input.Date) ?? throw new ArgumentException("Date must be yyyy-MM-dd.");
        if (date > today.AddDays(1)) throw new ArgumentException("That date is in the future.");
        var note = Blank(input.Note);
        if ((note?.Length ?? 0) > 2000) throw new ArgumentException("Notes are 2,000 characters at most.");

        var p = await GetAsync(userId, personId, ct);
        if (p == null) return null;
        var row = new PersonInteraction { UserId = userId, PersonId = personId, Date = Day(date), Kind = kind, Note = note, CreatedAt = Now() };
        _db.Interactions.Add(row);
        var latest = PeopleLogic.Latest(PeopleLogic.ParseDay(p.LastContactedAt), date)!.Value;
        if (Day(latest) != p.LastContactedAt) { p.LastContactedAt = Day(latest); p.UpdatedAt = Now(); }
        await _db.SaveChangesAsync(ct);
        await SyncUpcomingAsync(userId, ct);
        return row;
    }

    public async Task<bool> DeleteInteractionAsync(string userId, int personId, int interactionId, CancellationToken ct = default) =>
        await _db.Interactions.Where(i => i.Id == interactionId && i.PersonId == personId && i.UserId == userId).ExecuteDeleteAsync(ct) > 0;

    /// <summary>Logged interactions and shared meetings (from Meeting Manager), newest first.</summary>
    public async Task<List<TimelineEntry>> TimelineAsync(string userId, Person p, CancellationToken ct = default)
    {
        var entries = (await _db.Interactions.AsNoTracking().Where(i => i.UserId == userId && i.PersonId == p.Id)
                .OrderByDescending(i => i.Date).ThenByDescending(i => i.Id).Take(500).ToListAsync(ct))
            .Select(i => new TimelineEntry("interaction", i.Id, i.Date, i.Kind, KindTitle(i.Kind), i.Note, null)).ToList();
        var emails = p.Emails.Select(PeopleLogic.NormaliseEmail).OfType<string>().ToHashSet();
        if (emails.Count > 0)
            foreach (var m in await MeetingsAsync(userId, ct) ?? [])
                if (m.Attendees.Any(a => emails.Contains(a.Email)))
                    entries.Add(new TimelineEntry("meeting", m.Id, Day(m.Date), m.Kind, m.Title, null, _links.Url("meeting-manager", m.Path)));
        return entries.OrderByDescending(e => e.Date, StringComparer.Ordinal).Take(300).ToList();
    }

    private static string KindTitle(string kind) => kind switch
    {
        "met" => "Met in person", "call" => "Call", "message" => "Message", "email" => "Email", _ => "Conversation",
    };

    private async Task<List<SiblingSources.Meeting>?> MeetingsAsync(string userId, CancellationToken ct) =>
        _siblings.Meetings(await EmailOf(userId, ct));

    /// <summary>Email → the last day a past meeting with them happened.</summary>
    public static Dictionary<string, DateOnly> LastMeetingByEmail(IEnumerable<SiblingSources.Meeting>? meetings, DateOnly today)
    {
        var map = new Dictionary<string, DateOnly>();
        foreach (var m in meetings ?? [])
        {
            if (m.Date > today) continue;
            foreach (var a in m.Attendees)
                if (!map.TryGetValue(a.Email, out var d) || m.Date > d) map[a.Email] = m.Date;
        }
        return map;
    }

    // ── Imports ──────────────────────────────────────────────────────────────

    /// <summary>A card (photo scan or vCard): links to the matching person (email, then name) or creates one.</summary>
    public async Task<(Person Person, bool Created)> SaveCardAsync(string userId, CardContactInput card, string source, CancellationToken ct = default, bool sync = true)
    {
        var email = PeopleLogic.NormaliseEmail(card.Email);
        var phones = new[] { card.Mobile, card.Phone }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        var extra = new[] { string.IsNullOrWhiteSpace(card.Website) ? null : $"Website: {card.Website.Trim()}",
                            string.IsNullOrWhiteSpace(card.Address) ? null : $"Address: {card.Address.Trim()}",
                            string.IsNullOrWhiteSpace(card.Note) ? null : card.Note.Trim() }.OfType<string>().ToList();
        var name = card.Name?.Trim();
        if (string.IsNullOrEmpty(name)) name = email ?? throw new ArgumentException("The card needs at least a name or an email.");
        string? birthday = PeopleLogic.TryParseBirthday(card.Birthday, out var b) ? PeopleLogic.Format(b) : null;

        var people = await AllAsync(userId, ct);
        var match = PeopleLogic.FindMatch(people, p => p.Emails, p => p.Name, [email], name);
        if (match == null)
        {
            var clean = Clean(new PersonInput
            {
                Name = Trunc(name, 200), Emails = email == null ? [] : [email], Phones = phones.Take(PeopleLogic.MaxPhones).ToList(),
                Company = card.Company is { Length: > 200 } c ? c[..200] : card.Company, Role = card.Title is { Length: > 200 } t ? t[..200] : card.Title,
                Notes = extra.Count == 0 ? null : Trunc(string.Join("\n", extra), 4000), Tags = ["card"], Birthday = birthday,
            });
            return (await CreateAsync(userId, clean, source, ct, sync), true);
        }

        match.EmailsJson = Json.Of(PeopleLogic.Union(match.Emails, [email], max: PeopleLogic.MaxEmails));
        match.PhonesJson = Json.Of(PeopleLogic.Union(match.Phones, phones, PeopleLogic.PhoneKey, PeopleLogic.MaxPhones));
        match.Company ??= Blank(card.Company) is { } co ? Trunc(co, 200) : null;
        match.Role ??= Blank(card.Title) is { } ti ? Trunc(ti, 200) : null;
        match.Birthday ??= birthday;
        var missing = extra.Where(x => match.Notes?.Contains(x, StringComparison.OrdinalIgnoreCase) != true).ToList();
        if (missing.Count > 0) match.Notes = Trunc(string.Join("\n", new[] { match.Notes }.OfType<string>().Concat(missing)), 4000);
        match.UpdatedAt = Now();
        await _db.SaveChangesAsync(ct);
        if (sync) await SyncUpcomingAsync(userId, ct);
        return (match, false);
    }

    /// <summary>Every card in a pasted vCard file.</summary>
    public async Task<ImportResult> ImportVCardsAsync(string userId, string text, CancellationToken ct = default)
    {
        var cards = VCard.Parse(text);
        int created = 0, linked = 0, skipped = 0;
        foreach (var card in cards)
        {
            try
            {
                var (_, isNew) = await SaveCardAsync(userId, card, "vcard", ct, sync: false);
                if (isNew) created++; else linked++;
            }
            catch (ArgumentException) { skipped++; }
        }
        await SyncUpcomingAsync(userId, ct);
        return new ImportResult(created, linked, skipped, cards.Count == 0 ? "No contacts found. Paste text that starts with BEGIN:VCARD." : null);
    }

    /// <summary>Life Manager relationships, matched by name (they hold no email).</summary>
    public async Task<ImportResult> ImportLifeManagerAsync(string userId, CancellationToken ct = default)
    {
        var relationships = _siblings.Relationships(await EmailOf(userId, ct));
        if (relationships is null) return new ImportResult(0, 0, 0, "Life Manager isn't set up yet, so there are no relationships to bring in.");
        var people = await AllAsync(userId, ct);
        int created = 0, linked = 0, skipped = 0;
        foreach (var r in relationships)
        {
            if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 200) { skipped++; continue; }
            var circle = string.IsNullOrWhiteSpace(r.Circle) ? null : r.Circle.Trim().ToLowerInvariant();
            var last = PeopleLogic.ParseDay(r.LastContactedAt) is { } at ? Day(at) : null;
            var match = PeopleLogic.FindMatch(people, p => p.Emails, p => p.Name, [], r.Name);
            if (match == null)
            {
                if (people.Count >= MaxPeople) { skipped++; continue; }
                var row = await CreateAsync(userId, Clean(new PersonInput
                {
                    Name = r.Name, Notes = string.IsNullOrWhiteSpace(r.Notes) ? null : Trunc(r.Notes, 4000),
                    Tags = circle is { Length: <= 40 } ? [circle] : [], LastContactedAt = last,
                }), "life-manager", ct, sync: false);
                people.Add(row);
                created++;
                continue;
            }
            if (circle is { Length: <= 40 } && !match.Tags.Contains(circle) && match.Tags.Count < PeopleLogic.MaxTags)
                match.TagsJson = Json.Of(match.Tags.Append(circle));
            var newest = PeopleLogic.Latest(PeopleLogic.ParseDay(match.LastContactedAt), PeopleLogic.ParseDay(last));
            if (newest is { } n) match.LastContactedAt = Day(n);
            linked++;
        }
        await _db.SaveChangesAsync(ct);
        await SyncUpcomingAsync(userId, ct);
        return new ImportResult(created, linked, skipped);
    }

    /// <summary>
    /// Meeting Manager attendees: one person per address (the user's own and
    /// calendar/robot addresses skipped), matched by email then name; a past
    /// meeting moves their last contact forward.
    /// </summary>
    public async Task<ImportResult> ImportMeetingsAsync(string userId, DateOnly today, CancellationToken ct = default)
    {
        var email = await EmailOf(userId, ct);
        var meetings = _siblings.Meetings(email);
        if (meetings is null) return new ImportResult(0, 0, 0, "Meeting Manager isn't set up yet, so there are no attendees to bring in.");
        var self = PeopleLogic.NormaliseEmail(email);
        var attendees = new Dictionary<string, (string? Name, DateOnly? LastPast)>();
        int skipped = 0;
        foreach (var m in meetings)
            foreach (var a in m.Attendees)
            {
                if (a.Email == self || PeopleLogic.IsMachineAddress(a.Email)) { skipped++; continue; }
                attendees.TryGetValue(a.Email, out var cur);
                attendees[a.Email] = (cur.Name ?? a.Name, m.Date <= today ? PeopleLogic.Latest(cur.LastPast, m.Date) : cur.LastPast);
            }

        var people = await AllAsync(userId, ct);
        int created = 0, linked = 0;
        foreach (var (address, info) in attendees.OrderBy(a => a.Key, StringComparer.Ordinal))
        {
            var match = PeopleLogic.FindMatch(people, p => p.Emails, p => p.Name, [address], info.Name);
            if (match == null)
            {
                if (people.Count >= MaxPeople) { skipped++; continue; }
                var name = info.Name is { Length: > 0 and <= 200 } n ? n : address;
                var row = await CreateAsync(userId, Clean(new PersonInput
                {
                    Name = name, Emails = [address], LastContactedAt = info.LastPast is { } d ? Day(d) : null,
                }), "meetings", ct, sync: false);
                people.Add(row);
                created++;
                continue;
            }
            if (!match.Emails.Contains(address) && match.Emails.Count < PeopleLogic.MaxEmails)
                match.EmailsJson = Json.Of(match.Emails.Append(address));
            var newest = PeopleLogic.Latest(PeopleLogic.ParseDay(match.LastContactedAt), info.LastPast);
            if (newest is { } nd) match.LastContactedAt = Day(nd);
            linked++;
        }
        await _db.SaveChangesAsync(ct);
        await SyncUpcomingAsync(userId, ct);
        return new ImportResult(created, linked, skipped);
    }

    // ── Merge ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Folds <paramref name="otherIds"/> into <paramref name="keepId"/>: emails,
    /// phones and tags unioned, blanks filled, notes joined, interactions moved,
    /// then the others deleted. Null when any id isn't the user's.
    /// </summary>
    public async Task<Person?> MergeAsync(string userId, int keepId, IReadOnlyCollection<int> otherIds, CancellationToken ct = default)
    {
        var keep = await GetAsync(userId, keepId, ct);
        if (keep == null) return null;
        var ids = otherIds.Where(i => i != keepId).Distinct().ToList();
        var others = await _db.Persons.Where(p => p.UserId == userId && ids.Contains(p.Id)).ToListAsync(ct);
        if (others.Count != ids.Count) return null;
        if (others.Count == 0) return keep;

        Merge(keep, others);
        keep.UpdatedAt = Now();
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.SaveChangesAsync(ct);
        await _db.Interactions.Where(i => i.UserId == userId && ids.Contains(i.PersonId))
            .ExecuteUpdateAsync(u => u.SetProperty(i => i.PersonId, keep.Id), ct);
        _db.Persons.RemoveRange(others);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await SyncUpcomingAsync(userId, ct);
        return keep;
    }

    /// <summary>The field rules of a merge, applied to <paramref name="keep"/> in memory.</summary>
    public static void Merge(Person keep, IReadOnlyList<Person> others)
    {
        keep.EmailsJson = Json.Of(PeopleLogic.Union(keep.Emails, others.SelectMany(o => o.Emails), max: PeopleLogic.MaxEmails));
        keep.PhonesJson = Json.Of(PeopleLogic.Union(keep.Phones, others.SelectMany(o => o.Phones), PeopleLogic.PhoneKey, PeopleLogic.MaxPhones));
        keep.TagsJson = Json.Of(PeopleLogic.Union(keep.Tags, others.SelectMany(o => o.Tags), max: PeopleLogic.MaxTags));
        keep.Company ??= others.Select(o => o.Company).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
        keep.Role ??= others.Select(o => o.Role).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
        keep.Birthday ??= others.Select(o => o.Birthday).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
        var intervals = others.Select(o => o.ContactEveryDays).Append(keep.ContactEveryDays).Where(d => d is > 0).ToList();
        keep.ContactEveryDays = intervals.Count == 0 ? null : intervals.Min();
        var last = PeopleLogic.Latest(others.Select(o => PeopleLogic.ParseDay(o.LastContactedAt)).Append(PeopleLogic.ParseDay(keep.LastContactedAt)).ToArray());
        keep.LastContactedAt = last is { } l ? Day(l) : null;
        var notes = PeopleLogic.Union(new[] { keep.Notes }, others.Select(o => o.Notes), s => s.Trim());
        keep.Notes = notes.Count == 0 ? null : Trunc(string.Join("\n\n", notes), 4000);
    }

    // ── The shared upcoming list (AtriumUpcoming) ────────────────────────────

    /// <summary>The rows People publishes for these people: a catch-up and a birthday each, when they have one.</summary>
    public static List<AtriumUpcomingEntry> UpcomingRows(IEnumerable<PersonView> people, string updatedAt)
    {
        var rows = new List<AtriumUpcomingEntry>();
        foreach (var p in people)
        {
            if (p.ReconnectDueDate is { } due)
                rows.Add(new AtriumUpcomingEntry
                {
                    Source = "people", ItemId = $"{p.Id}:reconnect", Title = $"Catch up with {p.Name}",
                    Detail = p.LastContactedAt is { } last ? $"last in touch {last}" : "no contact logged yet",
                    Date = due, Route = $"/?id={p.Id}", UpdatedAt = updatedAt,
                });
            if (p.NextBirthday is { } bday)
                rows.Add(new AtriumUpcomingEntry
                {
                    Source = "people", ItemId = $"{p.Id}:birthday", Title = $"{p.Name}'s birthday",
                    Detail = p.TurningAge is { } age ? $"turns {age}" : "birthday",
                    Date = bday, Route = $"/?id={p.Id}", UpdatedAt = updatedAt,
                });
        }
        return rows;
    }

    /// <summary>
    /// Rewrites People's AtriumUpcoming rows. The table has no account column, so
    /// it holds Atrium's owner account's people only (local mode); for any other
    /// account this does nothing. Called after every change and hourly (birthdays
    /// move on to next year, catch-ups follow new meetings).
    /// </summary>
    public async Task SyncUpcomingAsync(string userId, CancellationToken ct = default)
    {
        try
        {
            if (!string.Equals(await EmailOf(userId, ct), LocalMode.OwnerEmail, StringComparison.OrdinalIgnoreCase)) return;
            var rows = UpcomingRows(await ViewsAsync(userId, DateOnly.FromDateTime(DateTime.Now), ct), Now());
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            await _db.AtriumUpcoming.Where(a => a.Source == "people").ExecuteDeleteAsync(ct);
            _db.AtriumUpcoming.AddRange(rows);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            _db.ChangeTracker.Clear();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The contact book itself is saved; the shared list catches up on the next refresh.
            _logger.LogWarning(ex, "People: couldn't refresh the AtriumUpcoming list");
        }
    }
}
