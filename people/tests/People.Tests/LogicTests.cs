using People.Api.Models;
using People.Api.Services;

namespace People.Tests;

public sealed class LogicTests
{
    [Theory]
    [InlineData(" Ana@Example.COM ", "ana@example.com")]
    [InlineData("mailto:ben@x.io", "ben@x.io")]
    [InlineData("<cy@x.io>", "cy@x.io")]
    [InlineData("not an email", null)]
    [InlineData("", null)]
    public void Emails_are_normalised(string input, string? expected) => Assert.Equal(expected, PeopleLogic.NormaliseEmail(input));

    [Fact]
    public void A_match_is_by_email_first_then_by_name()
    {
        var people = new[] { (Name: "Ana Lopez", Emails: new List<string>()), (Name: "A. Lopez", Emails: new List<string> { "ana@example.com" }) }
            .Select(p => new Person { Name = p.Name, EmailsJson = Json.Of(p.Emails) }).ToList();
        Assert.Equal("A. Lopez", PeopleLogic.FindMatch(people, p => p.Emails, p => p.Name, ["ANA@example.com"], "Ana Lopez")!.Name);
        Assert.Equal("Ana Lopez", PeopleLogic.FindMatch(people, p => p.Emails, p => p.Name, ["new@example.com"], "  ana   LOPEZ ")!.Name);
        Assert.Null(PeopleLogic.FindMatch(people, p => p.Emails, p => p.Name, [], "Someone Else"));
    }

    [Fact]
    public void Birthdays_roll_to_the_next_year_and_leap_days_fall_on_the_28th()
    {
        var today = new DateOnly(2026, 12, 29);
        Assert.Equal(new DateOnly(2026, 12, 31), PeopleLogic.NextBirthday("12-31", today));
        Assert.Equal(new DateOnly(2027, 1, 2), PeopleLogic.NextBirthday("1990-01-02", today));
        Assert.Equal(new DateOnly(2027, 2, 28), PeopleLogic.NextBirthday("02-29", today));
        Assert.Equal(37, PeopleLogic.TurningAge("1990-01-02", new DateOnly(2027, 1, 2)));
        Assert.Null(PeopleLogic.TurningAge("01-02", new DateOnly(2027, 1, 2)));
        Assert.False(PeopleLogic.TryParseBirthday("13-01", out _));
    }

    [Fact]
    public void A_catch_up_is_due_after_the_interval_from_the_last_contact_or_when_added()
    {
        var added = new DateOnly(2026, 1, 1);
        Assert.Null(PeopleLogic.ReconnectDue(null, null, added));
        Assert.Equal(new DateOnly(2026, 1, 31), PeopleLogic.ReconnectDue(30, null, added));
        Assert.Equal(new DateOnly(2026, 6, 11), PeopleLogic.ReconnectDue(10, new DateOnly(2026, 6, 1), added));
    }

    [Fact]
    public void A_meeting_counts_as_contact()
    {
        var p = new Person { Id = 1, Name = "Ana", EmailsJson = Json.Of(["ana@example.com"]), ContactEveryDays = 7, CreatedAt = "2026-01-01T00:00:00Z", LastContactedAt = "2026-11-01" };
        var today = new DateOnly(2026, 12, 29);
        var met = new Dictionary<string, DateOnly> { ["ana@example.com"] = new(2026, 12, 25) };
        var view = PeopleService.View(p, today, met);
        Assert.Equal("2026-12-25", view.LastContactedAt);
        Assert.False(view.ReconnectDue);
        Assert.Equal("2027-01-01", view.ReconnectDueDate);
        Assert.True(PeopleService.View(p, today).ReconnectDue);
    }

    [Fact]
    public void Last_meeting_per_email_ignores_future_meetings()
    {
        var today = new DateOnly(2026, 12, 29);
        var a = new SiblingSources.Attendee("ana@example.com", "Ana");
        var map = PeopleService.LastMeetingByEmail(
        [
            new(1, "calendar", "Old", new DateOnly(2026, 12, 1), "/calendar", [a]),
            new(2, "calendar", "Recent", new DateOnly(2026, 12, 20), "/calendar", [a]),
            new(3, "calendar", "Next", new DateOnly(2027, 1, 5), "/calendar", [a]),
        ], today);
        Assert.Equal(new DateOnly(2026, 12, 20), map["ana@example.com"]);
    }

    [Fact]
    public void Merge_unions_lists_fills_blanks_and_keeps_the_tightest_interval()
    {
        var keep = new Person { Name = "Ana", EmailsJson = Json.Of(["ana@example.com"]), PhonesJson = Json.Of(["+64 21 555 0101"]), ContactEveryDays = 30, Notes = "Sister" };
        var other = new Person { Name = "Ana L", EmailsJson = Json.Of(["ana@work.example", "ana@example.com"]), PhonesJson = Json.Of(["+64215550101"]),
            Company = "Acme", ContactEveryDays = 14, LastContactedAt = "2026-12-01", Notes = "Works at Acme", TagsJson = Json.Of(["work"]) };
        PeopleService.Merge(keep, [other]);
        Assert.Equal(["ana@example.com", "ana@work.example"], keep.Emails);
        Assert.Single(keep.Phones);
        Assert.Equal("Acme", keep.Company);
        Assert.Equal(14, keep.ContactEveryDays);
        Assert.Equal("2026-12-01", keep.LastContactedAt);
        Assert.Equal("Sister\n\nWorks at Acme", keep.Notes);
        Assert.Equal(["work"], keep.Tags);
    }

    [Fact]
    public void Attendee_lists_parse_in_any_casing_and_skip_junk()
    {
        var list = SiblingSources.ParseAttendees("""[{"Name":"Ana","Email":"ANA@example.com"},{"email":"ben@x.io"},"cy@x.io",{"Name":"No email"},42]""");
        Assert.Equal(["ana@example.com", "ben@x.io", "cy@x.io"], list.Select(a => a.Email));
        Assert.Equal("Ana", list[0].Name);
        Assert.Empty(SiblingSources.ParseAttendees("not json"));
    }

    [Fact]
    public void The_shared_list_has_a_row_per_catch_up_and_birthday()
    {
        var view = PeopleService.View(new Person { Id = 7, Name = "Ana", Birthday = "1986-01-02", ContactEveryDays = 7, CreatedAt = "2026-12-01" }, new DateOnly(2026, 12, 29));
        var rows = PeopleService.UpcomingRows([view], "now");
        Assert.Equal(["7:reconnect", "7:birthday"], rows.Select(r => r.ItemId));
        Assert.All(rows, r => { Assert.Equal("people", r.Source); Assert.Equal("/?id=7", r.Route); });
        Assert.Equal("2026-12-08", rows[0].Date);
        Assert.Equal("2027-01-02", rows[1].Date);
        Assert.Equal("turns 41", rows[1].Detail);
        Assert.Empty(PeopleService.UpcomingRows([PeopleService.View(new Person { Id = 8, Name = "Ben", CreatedAt = "2026-12-01" }, new DateOnly(2026, 12, 29))], "now"));
    }

    [Fact]
    public void VCards_parse_names_phones_birthdays_and_folded_lines()
    {
        var cards = VCard.Parse(
            "BEGIN:VCARD\nVERSION:3.0\nN:Lopez;Ana;María;Dr;\nitem1.EMAIL;type=INTERNET:ana@example.com\nTEL;TYPE=WORK:09 555 1234\nTEL;TYPE=CELL:021 555 0101\n" +
            "NOTE:Met at the\n  conference\\, in Wellington\nBDAY:--0214\nADR;TYPE=HOME:;;1 Main St;Wellington;;6011;NZ\nEND:VCARD\n" +
            "BEGIN:VCARD\nVERSION:2.1\nFN;ENCODING=QUOTED-PRINTABLE;CHARSET=UTF-8:Jos=C3=A9 Ruiz\nBDAY:19900501\nEND:VCARD\n" +
            "BEGIN:VCARD\nVERSION:3.0\nEND:VCARD\n");
        Assert.Equal(2, cards.Count);
        var ana = cards[0];
        Assert.Equal("Dr Ana María Lopez", ana.Name);
        Assert.Equal("ana@example.com", ana.Email);
        Assert.Equal("09 555 1234", ana.Phone);
        Assert.Equal("021 555 0101", ana.Mobile);
        Assert.Equal("Met at the conference, in Wellington", ana.Note);
        Assert.Equal("02-14", ana.Birthday);
        Assert.Equal("1 Main St, Wellington, 6011, NZ", ana.Address);
        Assert.Equal("José Ruiz", cards[1].Name);
        Assert.Equal("1990-05-01", cards[1].Birthday);
        Assert.Empty(VCard.Parse("no cards here"));
        Assert.Throws<ArgumentException>(() => VCard.Parse(new string('x', VCard.MaxChars + 1)));
    }

    [Fact]
    public void A_card_reply_is_read_even_with_chatter_around_it()
    {
        var card = CardScan.ParseReply("Sure!\n```json\n{\"name\":\"Ana Lopez\",\"email\":\"ana@example.com\",\"title\":\"\",\"company\":\"Acme\"}\n```");
        Assert.NotNull(card);
        Assert.Equal("Ana Lopez", card!.Name);
        Assert.Null(card.Title);
        Assert.Null(CardScan.ParseReply("{\"error\":\"not-card\"}"));
        Assert.Throws<FormatException>(() => CardScan.ParseReply("no json"));
    }

    [Theory]
    [InlineData("data:image/jpeg;base64,/9j/4AAQ", null)]
    [InlineData("iVBORw0KGgo=", null)]
    [InlineData("data:image/svg+xml;base64,PHN2Zz4=", "Use a JPEG, PNG or WebP photo.")]
    [InlineData("data:image/png;base64,***", "That photo couldn't be read.")]
    public void Photos_are_checked_before_they_reach_the_ai(string data, string? problem) => Assert.Equal(problem, CardScan.Check(data));
}
