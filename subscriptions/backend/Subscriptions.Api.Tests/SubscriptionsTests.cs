using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Subscriptions.Api.Features;

namespace Subscriptions.Api.Tests;

public class StatementParserTests
{
    private static List<string[]> Csv(string text) => StatementParser.ReadRecords(Encoding.UTF8.GetBytes(text), "statement.csv");

    [Fact]
    public void Reads_a_signed_amount_column_with_day_first_dates_quotes_and_thousands()
    {
        var csv = "Date,Description,Amount,Balance\n" +
                  "03/01/2026,\"NETFLIX.COM, LOS GATOS CA\",-15.99,\"1,234.00\"\n" +
                  "15/01/2026,SALARY ACME LTD,\"3,250.00\",\"4,484.00\"\n" +
                  "28/01/2026,\"Rent, flat 2\",\"-1,200.50\",\"3,283.50\"\n";
        var a = StatementParser.Analyze(Csv(csv));
        Assert.False(a.NeedsMapping, string.Join("; ", a.Issues));
        Assert.Equal("dmy", a.Mapping.DateOrder);
        Assert.Equal(3, a.Transactions.Count);
        var netflix = a.Transactions[0];
        Assert.Equal(new DateTime(2026, 1, 3), netflix.Date);
        Assert.Equal("NETFLIX.COM, LOS GATOS CA", netflix.Description);
        Assert.Equal(15.99m, netflix.Amount);
        Assert.True(netflix.IsSpending);
        Assert.False(a.Transactions[1].IsSpending);
        Assert.Equal(1200.50m, a.Transactions[2].Amount);
    }

    [Fact]
    public void Month_first_dates_are_detected_from_a_day_above_twelve()
    {
        var csv = "Posted Date,Payee,Amount\n01/05/2026,SPOTIFY,-11.99\n01/20/2026,COFFEE,-4.50\n02/05/2026,SPOTIFY,-11.99\n";
        var a = StatementParser.Analyze(Csv(csv));
        Assert.Equal("mdy", a.Mapping.DateOrder);
        Assert.Equal(new DateTime(2026, 1, 20), a.Transactions[1].Date);
        Assert.False(a.NeedsMapping);
    }

    [Fact]
    public void Ambiguous_dates_follow_the_statement_order_and_flag_only_when_that_fails()
    {
        // Every day is 12 or under; read day-first the rows are in order, month-first they are not.
        var ordered = new[] { "01/02/2026", "05/02/2026", "10/02/2026", "02/03/2026" };
        Assert.Equal(("dmy", true), StatementParser.DetectDateOrder(ordered));
        var monthFirst = new[] { "02/01/2026", "02/05/2026", "02/10/2026", "03/02/2026" };
        Assert.Equal(("mdy", true), StatementParser.DetectDateOrder(monthFirst));
        Assert.False(StatementParser.DetectDateOrder(new[] { "03/04/2026" }).Sure);
    }

    [Fact]
    public void Separate_debit_and_credit_columns_and_a_preamble_above_the_header()
    {
        var csv = "Account,12-3456-7890123-00\nStatement period,Jan 2026\n\n" +
                  "Transaction Date,Details,Debit,Credit,Balance\n" +
                  "2026-01-04,Spark Mobile 021*1234,45.00,,100.00\n" +
                  "2026-01-05,Refund,,10.00,110.00\n";
        var a = StatementParser.Analyze(Csv(csv));
        Assert.False(a.NeedsMapping, string.Join("; ", a.Issues));
        Assert.Equal(2, a.Mapping.HeaderRow); // blank lines are dropped
        Assert.NotNull(a.Mapping.Debit);
        Assert.NotNull(a.Mapping.Credit);
        Assert.Equal(2, a.Transactions.Count);
        Assert.True(a.Transactions[0].IsSpending);
        Assert.Equal(45m, a.Transactions[0].Amount);
        Assert.False(a.Transactions[1].IsSpending);
    }

    [Fact]
    public void Card_statements_with_positive_spending_and_month_names()
    {
        var csv = "Date,Description,Amount\n4 Jan 2026,ICLOUD STORAGE,2.99\n11 Jan 2026,BOOKSHOP,25.00\n20 Jan 2026,PAYMENT THANK YOU,-200.00\n4 Feb 2026,ICLOUD STORAGE,2.99\n";
        var a = StatementParser.Analyze(Csv(csv));
        Assert.Equal("positive", a.Mapping.SpendingSign);
        Assert.True(a.Transactions.Single(t => t.Description == "BOOKSHOP").IsSpending);
        Assert.False(a.Transactions.Single(t => t.Description.StartsWith("PAYMENT")).IsSpending);
    }

    [Fact]
    public void An_even_split_of_signs_asks_for_a_mapping()
    {
        var csv = "Date,Description,Amount\n2026-01-01,A,-1\n2026-01-02,B,1\n2026-01-03,C,-1\n2026-01-04,D,1\n";
        var a = StatementParser.Analyze(Csv(csv));
        Assert.True(a.NeedsMapping);
        var fixedUp = StatementParser.Analyze(Csv(csv), new ColumnMapping { HeaderRow = 0, Date = 0, Description = 1, Amount = 2, SpendingSign = "positive" });
        Assert.False(fixedUp.NeedsMapping);
        Assert.True(fixedUp.Transactions.Single(t => t.Description == "B").IsSpending);
    }

    [Theory]
    [InlineData("1,234.56", 1234.56, null, null)]
    [InlineData("-12.00", -12.00, null, null)]
    [InlineData("(12.00)", -12.00, null, null)]
    [InlineData("12.00-", -12.00, null, null)]
    [InlineData("12.00 DR", 12.00, null, true)]
    [InlineData("12.00 CR", 12.00, null, false)]
    [InlineData("£9.99", 9.99, "£", null)]
    [InlineData("NZ$15.99", 15.99, "NZ$", null)]
    [InlineData("-€1.234,56", -1234.56, "€", null)]
    [InlineData("1 234,50 EUR", 1234.50, "EUR", null)]
    public void Amount_formats(string raw, double expected, string? currency, bool? debit)
    {
        Assert.True(StatementParser.TryParseAmount(raw, out var v, out var hint, out var marker));
        Assert.Equal((decimal)expected, v);
        Assert.Equal(currency, hint);
        Assert.Equal(debit, marker);
    }

    [Fact]
    public void Currency_column_and_symbols()
    {
        var csv = "Date,Description,Amount,Currency\n2026-01-01,SPOTIFY,-11.99,gbp\n";
        var a = StatementParser.Analyze(Csv(csv), defaultCurrency: "NZD");
        Assert.Equal("GBP", a.Transactions[0].Currency);
        Assert.Equal("NZD", StatementParser.NormaliseCurrency("$", "NZD"));
        Assert.Equal("AUD", StatementParser.NormaliseCurrency("A$"));
    }

    [Fact]
    public void Excel_serial_dates_parse()
    {
        Assert.Equal(new DateTime(2026, 1, 5), StatementParser.ParseDate("46027", "dmy"));
        Assert.Equal(new DateTime(2026, 1, 5), StatementParser.ParseDate("2026-01-05T10:00:00", "mdy"));
    }
}

public class RecurringDetectorTests
{
    private static StatementTransaction Spend(string date, string desc, decimal amount, string cur = "NZD") =>
        new(DateTime.Parse(date), desc, amount, cur, true);

    [Theory]
    [InlineData("VISA PURCHASE 4835****1234 NETFLIX.COM 12/03 LOS GATOS CA", "NETFLIX")]
    [InlineData("POS SPOTIFY P1A2B3C4D5 STOCKHOLM SE", "SPOTIFY")]
    [InlineData("PAYPAL *DISNEYPLUS 4029357733", "DISNEYPLUS")]
    [InlineData("Spark Mobile 021*1234 Ref 88213344", "SPARK MOBILE")]
    [InlineData("DIRECT DEBIT GENESIS ENERGY 1234567", "GENESIS ENERGY")]
    public void Merchant_keys_drop_cards_dates_references_and_places(string description, string key)
    {
        Assert.Equal(key, MerchantNormalizer.Key(description));
    }

    [Fact]
    public void The_same_merchant_groups_across_months_despite_changing_references()
    {
        Assert.Equal(MerchantNormalizer.Key("NETFLIX.COM 866-579-7172 CA 03/01"), MerchantNormalizer.Key("NETFLIX.COM 866-579-7172 CA 03/02"));
        Assert.Equal(MerchantNormalizer.Key("AMZN Mktp US*2K4L81234"), MerchantNormalizer.Key("AMZN Mktp US*9Z9Q7777X"));
    }

    [Fact]
    public void Monthly_with_weekend_jitter_and_month_ends()
    {
        // The 31st, then February's last day, then a weekend pushed to the 2nd.
        var tx = new[]
        {
            Spend("2026-01-31", "GYM MEMBERSHIP", 30), Spend("2026-02-28", "GYM MEMBERSHIP", 30),
            Spend("2026-03-31", "GYM MEMBERSHIP", 30), Spend("2026-05-02", "GYM MEMBERSHIP", 30),
        };
        var c = Assert.Single(RecurringDetector.Detect(tx));
        Assert.Equal("monthly", c.Cadence);
        Assert.False(c.AmountVaries);
        Assert.Equal("fitness", c.Category);
        Assert.Equal(new DateTime(2026, 5, 31), c.NextExpected);
    }

    [Theory]
    [InlineData(7, "weekly")]
    [InlineData(14, "fortnightly")]
    [InlineData(91, "quarterly")]
    public void Other_cadences(int step, string cadence)
    {
        var start = new DateTime(2025, 1, 6);
        var jitter = new[] { 0, 1, -1, 0 };
        var tx = Enumerable.Range(0, 4).Select(i => Spend(start.AddDays(i * step + jitter[i]).ToString("yyyy-MM-dd"), "MY FOOD BAG", 79.99m)).ToList();
        Assert.Equal(cadence, Assert.Single(RecurringDetector.Detect(tx)).Cadence);
    }

    [Fact]
    public void Yearly_needs_two_charges_and_everything_else_three()
    {
        var yearly = RecurringDetector.Detect(new[] { Spend("2025-03-10", "DOMAIN RENEWAL", 25), Spend("2026-03-12", "DOMAIN RENEWAL", 25) });
        Assert.Equal("yearly", Assert.Single(yearly).Cadence);
        Assert.Empty(RecurringDetector.Detect(new[] { Spend("2026-01-10", "NETFLIX", 15.99m), Spend("2026-02-10", "NETFLIX", 15.99m) }));
    }

    [Fact]
    public void Irregular_spending_is_not_a_subscription()
    {
        var tx = new[] { "2026-01-02", "2026-01-03", "2026-01-09", "2026-01-30", "2026-02-01" }.Select(d => Spend(d, "COUNTDOWN", 50));
        Assert.Empty(RecurringDetector.Detect(tx));
    }

    [Fact]
    public void Amount_changes_are_flagged_and_two_plans_from_one_merchant_split()
    {
        var power = new[] { Spend("2026-01-15", "GENESIS ENERGY", 120), Spend("2026-02-15", "GENESIS ENERGY", 180), Spend("2026-03-15", "GENESIS ENERGY", 95) };
        Assert.True(Assert.Single(RecurringDetector.Detect(power)).AmountVaries);

        var apple = new[] { "2026-01-05", "2026-02-05", "2026-03-05" }
            .SelectMany(d => new[] { Spend(d, "APPLE.COM/BILL", 2.99m), Spend(d, "APPLE.COM/BILL", 14.99m) });
        var found = RecurringDetector.Detect(apple);
        Assert.Equal(2, found.Count);
        Assert.All(found, f => Assert.False(f.AmountVaries));
    }

    [Fact]
    public void A_single_price_rise_keeps_every_charge_in_one_subscription()
    {
        var tx = new[] { "2026-01-05", "2026-02-05", "2026-03-05", "2026-04-05" }.Select(d => Spend(d, "NETFLIX", 15.99m))
            .Concat(new[] { Spend("2026-05-05", "NETFLIX", 17.99m), Spend("2026-06-05", "NETFLIX", 17.99m) });
        var c = Assert.Single(RecurringDetector.Detect(tx));
        Assert.Equal(6, c.Charges.Count);
        Assert.Equal(17.99m, c.Amount);
        Assert.False(c.AmountVaries);
    }

    [Fact]
    public void A_one_off_purchase_from_a_subscription_merchant_is_left_out()
    {
        var tx = new[] { "2026-01-22", "2026-02-22", "2026-03-22", "2026-04-22" }.Select(d => Spend(d, "APPLE.COM/BILL", 12.99m))
            .Append(Spend("2026-03-01", "APPLE.COM/BILL", 0.99m));
        var c = Assert.Single(RecurringDetector.Detect(tx));
        Assert.Equal(4, c.Charges.Count);
    }

    [Fact]
    public void Credits_and_other_currencies_do_not_mix()
    {
        var tx = new[]
        {
            Spend("2026-01-01", "SPOTIFY", 11.99m, "NZD"), Spend("2026-02-01", "SPOTIFY", 11.99m, "NZD"), Spend("2026-03-01", "SPOTIFY", 11.99m, "USD"),
            new StatementTransaction(new DateTime(2026, 3, 1), "SPOTIFY", 11.99m, "NZD", false),
        };
        Assert.Empty(RecurringDetector.Detect(tx));
    }
}

public class SubscriptionMathTests
{
    private static readonly DateTime Today = new(2026, 6, 1);
    private static SubscriptionMath.FlagInput Sub(int id, string category = "video", DateTime? next = null, DateTime? reviewed = null, DateTime? remind = null, params decimal[] amounts) =>
        new(id, "active", category, next, reviewed, remind, amounts.Select((a, i) => new Charge(Today.AddMonths(i - amounts.Length), a)).ToList());

    [Fact]
    public void Costs_per_month_and_year()
    {
        Assert.Equal(43.33m, SubscriptionMath.Monthly(10, "weekly"));
        Assert.Equal(520m, SubscriptionMath.Yearly(10, "weekly"));
        Assert.Equal(10m, SubscriptionMath.Monthly(120, "yearly"));
        Assert.Equal(40m, SubscriptionMath.Yearly(10, "quarterly"));
    }

    [Fact]
    public void Flags()
    {
        var rise = Sub(1, "software", Today.AddDays(5), Today.AddDays(-10), null, 10m, 10.6m);
        var music1 = Sub(2, "music", Today.AddDays(-8), Today.AddDays(-100), null, 12m);
        var music2 = Sub(3, "music", Today.AddDays(3), null, Today.AddDays(10), 12m);
        var all = new[] { rise, music1, music2 };
        Assert.Equal(new[] { "price-up" }, SubscriptionMath.Flags(rise, all, Today));
        Assert.Equal(new[] { "review", "missing", "duplicate" }, SubscriptionMath.Flags(music1, all, Today));
        // Snoozed: no review flag until the reminder date.
        Assert.Equal(new[] { "duplicate" }, SubscriptionMath.Flags(music2, all, Today));
        // The rise stays flagged at the new price for 90 days, then drops off.
        var steady = new SubscriptionMath.FlagInput(5, "active", "software", null, Today, null,
            new[] { new Charge(Today.AddDays(-75), 10m), new Charge(Today.AddDays(-45), 12m), new Charge(Today.AddDays(-15), 12m) });
        Assert.Equal(new[] { "price-up" }, SubscriptionMath.Flags(steady, all, Today));
        Assert.DoesNotContain("price-up", SubscriptionMath.Flags(steady, all, Today.AddDays(60)));
        // A 5% rise exactly is not flagged.
        Assert.Empty(SubscriptionMath.Flags(Sub(4, "software", null, Today, null, 10m, 10.5m), all, Today));
    }
}

public class SubscriptionsApiTests : IClassFixture<TestApp>
{
    private readonly TestApp _factory;
    public SubscriptionsApiTests(TestApp factory) => _factory = factory;

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static MultipartFormDataContent Statement(string csv, string? mapping = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(file, "file", "statement.csv");
        form.Add(new StringContent("NZD"), "currency");
        if (mapping != null) form.Add(new StringContent(mapping), "mapping");
        return form;
    }

    /// <summary>Five months ago, so a rise in the last statement is recent.</summary>
    private static readonly DateTime Base = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1).AddMonths(-5);

    private static string Months(string merchant, decimal amount, int fromMonth, int count, int day = 5) =>
        string.Concat(Enumerable.Range(0, count).Select(i => $"{Base.AddMonths(fromMonth + i).AddDays(day - 1):dd/MM/yyyy},{merchant},-{amount}\n"));

    [Fact]
    public async Task Crud_review_and_other_users_get_404()
    {
        var (client, _, _) = await _factory.SignInAsync();
        var created = await JsonAsync(await client.PostAsJsonAsync("/api/subscriptions", new { name = "Gym", category = "fitness", cadence = "monthly", amount = 45.5, currency = "nzd", nextExpected = "2030-01-15" }));
        var id = created.GetProperty("id").GetInt32();
        Assert.Equal("NZD", created.GetProperty("currency").GetString());
        Assert.Equal(546m, created.GetProperty("yearlyCost").GetDecimal());

        var updated = await JsonAsync(await client.PutAsJsonAsync($"/api/subscriptions/{id}", new { amount = 50, cadence = "fortnightly" }));
        Assert.Equal(108.33m, updated.GetProperty("monthlyCost").GetDecimal());
        Assert.Equal("Gym", updated.GetProperty("name").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/subscriptions", new { name = "X", cadence = "hourly", amount = 1 })).StatusCode);

        var kept = await JsonAsync(await client.PostAsJsonAsync($"/api/subscriptions/{id}/review", new { decision = "keep" }));
        Assert.DoesNotContain("review", kept.GetProperty("flags").EnumerateArray().Select(f => f.GetString()));
        var cancelled = await JsonAsync(await client.PostAsJsonAsync($"/api/subscriptions/{id}/review", new { decision = "cancel" }));
        Assert.Equal("cancelled", cancelled.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, cancelled.GetProperty("nextExpected").ValueKind);

        var (other, _, _) = await _factory.SignInAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/subscriptions/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"/api/subscriptions/{id}", new { name = "Mine" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/subscriptions/{id}/review", new { decision = "keep" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/subscriptions/{id}")).StatusCode);
        Assert.Empty((await JsonAsync(await other.GetAsync("/api/subscriptions"))).GetProperty("items").EnumerateArray());

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/subscriptions/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/subscriptions/{id}")).StatusCode);
    }

    [Fact]
    public async Task Statement_upload_import_and_merging_a_later_statement()
    {
        var (client, _, _) = await _factory.SignInAsync();
        var first = "Date,Description,Amount\n" + Months("NETFLIX.COM 12345", 15.99m, 0, 3) + Months("SPOTIFY P1A2B3", 11.99m, 0, 3, 20) + Months("COUNTDOWN", 82.10m, 1, 1, 7);
        var found = await JsonAsync(await client.PostAsync("/api/subscriptions/statement", Statement(first)));
        Assert.False(found.GetProperty("needsMapping").GetBoolean());
        var candidates = found.GetProperty("candidates").EnumerateArray().ToList();
        Assert.Equal(new[] { "Netflix", "Spotify" }, candidates.Select(c => c.GetProperty("name").GetString()));
        Assert.All(candidates, c => Assert.Equal("NZD", c.GetProperty("currency").GetString()));

        var import = await JsonAsync(await client.PostAsJsonAsync("/api/subscriptions/import", new { items = candidates }));
        Assert.Equal(2, import.GetProperty("created").GetInt32());
        Assert.Equal(6, import.GetProperty("chargesAdded").GetInt32());

        // A later statement overlapping March: only April's and May's charges are new, and May's price rose.
        var second = "Date,Description,Amount\n" + Months("NETFLIX.COM 99999", 15.99m, 2, 1) + Months("COUNTDOWN", 30m, 2, 1, 20)
            + Months("NETFLIX.COM 88888", 15.99m, 3, 1) + Months("NETFLIX.COM 77777", 17.99m, 4, 1);
        var again = await JsonAsync(await client.PostAsync("/api/subscriptions/statement", Statement(second)));
        var netflix = Assert.Single(again.GetProperty("candidates").EnumerateArray().ToList());
        Assert.True(netflix.GetProperty("existingId").GetInt32() > 0);
        var merge = await JsonAsync(await client.PostAsJsonAsync("/api/subscriptions/import", new { items = new[] { netflix } }));
        Assert.Equal(0, merge.GetProperty("created").GetInt32());
        Assert.Equal(1, merge.GetProperty("merged").GetInt32());
        Assert.Equal(2, merge.GetProperty("chargesAdded").GetInt32());

        var list = await JsonAsync(await client.GetAsync("/api/subscriptions"));
        var items = list.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        var n = items.Single(i => i.GetProperty("name").GetString() == "Netflix");
        Assert.Equal(5, n.GetProperty("chargeCount").GetInt32());
        Assert.Equal(17.99m, n.GetProperty("amount").GetDecimal());
        Assert.Equal(Base.AddMonths(5).AddDays(4).ToString("yyyy-MM-dd"), n.GetProperty("nextExpected").GetString());
        Assert.Contains("price-up", n.GetProperty("flags").EnumerateArray().Select(f => f.GetString()));
        var totals = Assert.Single(list.GetProperty("totals").EnumerateArray().ToList());
        Assert.Equal("NZD", totals.GetProperty("currency").GetString());
        Assert.Equal(29.98m, totals.GetProperty("monthly").GetDecimal());

        var detail = await JsonAsync(await client.GetAsync($"/api/subscriptions/{n.GetProperty("id").GetInt32()}"));
        Assert.Equal(5, detail.GetProperty("charges").GetArrayLength());
    }

    [Fact]
    public async Task An_unsure_statement_asks_for_columns_and_rejects_bad_files()
    {
        var (client, _, _) = await _factory.SignInAsync();
        var csv = "When,What,How much\n2026-01-01,A,-1\n2026-01-02,B,1\n";
        var r = await JsonAsync(await client.PostAsync("/api/subscriptions/statement", Statement(csv)));
        Assert.True(r.GetProperty("needsMapping").GetBoolean());
        Assert.Equal(new[] { "When", "What", "How much" }, r.GetProperty("headers").EnumerateArray().Select(h => h.GetString()));

        var mapped = await JsonAsync(await client.PostAsync("/api/subscriptions/statement",
            Statement(csv, JsonSerializer.Serialize(new { headerRow = 0, date = 0, description = 1, amount = 2, spendingSign = "negative" }))));
        Assert.False(mapped.GetProperty("needsMapping").GetBoolean());
        Assert.Equal(2, mapped.GetProperty("transactionCount").GetInt32());

        var bad = new MultipartFormDataContent { { new ByteArrayContent(new byte[] { 1, 2, 3 }), "file", "statement.exe" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/subscriptions/statement", bad)).StatusCode);
    }

    [Fact]
    public async Task AtriumUpcoming_holds_next_charges_and_yearly_renewal_notices_and_follows_changes()
    {
        var (client, _, _) = await _factory.SignInAsync();
        var today = DateTime.UtcNow.Date;
        var soon = today.AddDays(20).ToString("yyyy-MM-dd");
        var monthly = await JsonAsync(await client.PostAsJsonAsync("/api/subscriptions", new { name = "Netflix", category = "video", cadence = "monthly", amount = 15.99, currency = "NZD", nextExpected = today.AddDays(3).ToString("yyyy-MM-dd") }));
        var yearly = await JsonAsync(await client.PostAsJsonAsync("/api/subscriptions", new { name = "Domain", category = "software", cadence = "yearly", amount = 25, currency = "NZD", nextExpected = soon }));
        var paused = await JsonAsync(await client.PostAsJsonAsync("/api/subscriptions", new { name = "Paused", cadence = "monthly", amount = 5, currency = "NZD", nextExpected = soon }));
        var mid = monthly.GetProperty("id").GetInt32();
        var yid = yearly.GetProperty("id").GetInt32();
        var pid = paused.GetProperty("id").GetInt32();
        await JsonAsync(await client.PutAsJsonAsync($"/api/subscriptions/{pid}", new { status = "paused" }));

        List<object?[]> Rows() => TestApp.Query(_factory.DbPath,
            @"SELECT ""ItemId"", ""Title"", ""Detail"", ""Date"", ""Route"", ""Source"", ""UpdatedAt"" FROM ""AtriumUpcoming"" WHERE ""Source"" = 'subscriptions' AND (""ItemId"" LIKE $a OR ""ItemId"" LIKE $b OR ""ItemId"" LIKE $c)",
            ("$a", $"{mid}%"), ("$b", $"{yid}%"), ("$c", $"{pid}%"));
        var rows = Rows();
        Assert.Equal(3, rows.Count);
        Assert.Contains(rows, r => (string)r[0]! == $"{mid}" && (string)r[3]! == today.AddDays(3).ToString("yyyy-MM-dd") && (string)r[2]! == "NZD 15.99 · monthly charge");
        Assert.Contains(rows, r => (string)r[0]! == $"{yid}" && (string)r[3]! == soon);
        Assert.Contains(rows, r => (string)r[0]! == $"{yid}:renewal" && (string)r[3]! == today.AddDays(6).ToString("yyyy-MM-dd") && ((string)r[1]!).Contains("renews"));
        Assert.All(rows, r => { Assert.Equal("/", r[4]); Assert.False(string.IsNullOrEmpty((string?)r[6])); });

        // Rewritten when the item changes: a new date, then cancelled, then deleted.
        var later = today.AddDays(9).ToString("yyyy-MM-dd");
        await JsonAsync(await client.PutAsJsonAsync($"/api/subscriptions/{mid}", new { nextExpected = later }));
        Assert.Contains(Rows(), r => (string)r[0]! == $"{mid}" && (string)r[3]! == later);
        await JsonAsync(await client.PostAsJsonAsync($"/api/subscriptions/{yid}/review", new { decision = "cancel" }));
        Assert.DoesNotContain(Rows(), r => ((string)r[0]!).StartsWith($"{yid}"));
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/subscriptions/{mid}")).StatusCode);
        Assert.Empty(Rows());
    }

    [Fact]
    public void Upcoming_entries_skip_past_dates_and_inactive_subscriptions()
    {
        var today = new DateTime(2026, 6, 1);
        Assert.Empty(UpcomingWriter.EntriesFor(1, "Gone", "cancelled", "monthly", 5, "NZD", today.AddDays(2), today));
        Assert.Empty(UpcomingWriter.EntriesFor(1, "Late", "active", "monthly", 5, "NZD", today.AddDays(-1), today));
        var yearly = UpcomingWriter.EntriesFor(2, "Domain", "active", "yearly", 25, "NZD", today.AddDays(10), today);
        Assert.Equal(new[] { "2" }, yearly.Select(e => e.ItemId));   // the notice day is already past
        Assert.Equal(2, UpcomingWriter.EntriesFor(2, "Domain", "active", "yearly", 25, "NZD", today.AddDays(30), today).Count);
    }

    [Fact]
    public async Task Every_endpoint_needs_a_session()
    {
        var anon = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/subscriptions")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/subscriptions/import", new { items = Array.Empty<object>() })).StatusCode);
    }

    [Fact]
    public async Task Xlsx_statements_are_read()
    {
        var (client, _, _) = await _factory.SignInAsync();
        var rows = new List<string[]> { new[] { "Date", "Description", "Amount" } };
        rows.AddRange(Enumerable.Range(0, 3).Select(i => new[] { Base.AddMonths(i).AddDays(9).ToString("yyyy-MM-dd"), "DROPBOX", "-11.99" }));
        var form = new MultipartFormDataContent { { new ByteArrayContent(XlsxFixture.Make(rows)), "file", "statement.xlsx" }, { new StringContent("NZD"), "currency" } };
        var r = await JsonAsync(await client.PostAsync("/api/subscriptions/statement", form));
        var c = Assert.Single(r.GetProperty("candidates").EnumerateArray().ToList());
        Assert.Equal("Dropbox", c.GetProperty("name").GetString());
        Assert.Equal("cloud-storage", c.GetProperty("category").GetString());
    }

    [Fact]
    public async Task Tidy_names_reports_when_ai_is_not_set_up()
    {
        var (client, _, _) = await _factory.SignInAsync();
        var r = await client.PostAsJsonAsync("/api/subscriptions/tidy-names", new { names = new[] { "AMZN MKTP" } });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
    }
}
