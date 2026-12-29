using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using TaxPack.Api.Controllers;
using TaxPack.Api.Features;

namespace TaxPack.Api.Tests;

public class TaxYearTests
{
    [Theory]
    // New Zealand: 1 April.
    [InlineData(4, 1, "2026-03-31", 2025)]
    [InlineData(4, 1, "2026-04-01", 2026)]
    // United Kingdom: 6 April.
    [InlineData(4, 6, "2026-04-05", 2025)]
    [InlineData(4, 6, "2026-04-06", 2026)]
    // Australia: 1 July.
    [InlineData(7, 1, "2026-06-30", 2025)]
    [InlineData(7, 1, "2026-07-01", 2026)]
    // Calendar year.
    [InlineData(1, 1, "2026-01-01", 2026)]
    [InlineData(1, 1, "2025-12-31", 2025)]
    public void Boundaries(int month, int day, string date, int startYear)
    {
        Assert.Equal(startYear, TaxYear.StartYearOf(DateTime.Parse(date), month, day));
        var range = TaxYear.For(startYear, month, day);
        Assert.True(range.Contains(DateTime.Parse(date)));
        Assert.False(range.Contains(range.Start.AddDays(-1)));
        Assert.False(range.Contains(range.End.AddDays(1)));
    }

    [Fact]
    public void Labels_and_ranges()
    {
        var uk = TaxYear.For(2025, 4, 6);
        Assert.Equal("2025–26", uk.Label);
        Assert.Equal(new DateTime(2026, 4, 5), uk.End);
        Assert.Equal("2026", TaxYear.For(2026, 1, 1).Label);
        Assert.Equal(new DateTime(2026, 12, 31), TaxYear.For(2026, 1, 1).End);
        Assert.False(TaxYear.IsValidStart(2, 29));
        Assert.True(TaxYear.IsValidStart(2, 28));
        Assert.False(TaxYear.IsValidStart(4, 31));
    }
}

public class TaxPackBuilderTests
{
    private static readonly TaxYearRange Year = TaxYear.For(2025, 4, 1);

    private static Pack Build(IReadOnlyList<SourceItem> items, Dictionary<(string, int), string>? overrides = null, TaxCategory[]? categories = null) =>
        TaxPackBuilder.Build(Year, items, categories ?? TaxPackBuilder.DefaultCategories, TaxPackBuilder.DefaultMapping, overrides ?? new());

    [Fact]
    public void The_same_spend_in_two_sources_counts_once()
    {
        var items = new[]
        {
            new SourceItem("subscription", 9, new DateTime(2025, 6, 1), "Netflix", 15.99m, "NZD", "video"),
            new SourceItem("receipt", 1, new DateTime(2025, 6, 1), "NETFLIX.COM", 15.99m, "NZD", "entertainment"),
            new SourceItem("bill", 2, new DateTime(2025, 6, 1), "Netflix", 15.99m, "USD", "subscription"),   // other currency: kept
            new SourceItem("receipt", 3, new DateTime(2025, 6, 1), "Netflix", 15.99m, "NZD", "entertainment"), // same source: kept
            new SourceItem("bill", 4, new DateTime(2025, 6, 2), "Netflix", 15.99m, "NZD", "subscription"),   // other day: kept
        };
        var p = Build(items);
        Assert.Equal(1, p.DuplicatesSkipped);
        Assert.Equal(4, p.Items.Count);
        Assert.DoesNotContain(p.Items, i => i.Source == "subscription");
        Assert.Equal(new[] { 2, 2, 0, 0 }, p.Sources.Select(s => s.Included));
        Assert.Equal(1, p.Sources.Single(s => s.Source == "subscription").Found);
    }

    [Fact]
    public void Totals_are_per_currency_and_category_with_a_deductible_subtotal()
    {
        var categories = TaxPackBuilder.DefaultCategories.Select(c => c.Name == "Office & supplies" ? c with { Deductible = true } : c).ToArray();
        var items = new[]
        {
            new SourceItem("receipt", 1, new DateTime(2025, 4, 1), "Warehouse Stationery", 40m, "NZD", "office"),
            new SourceItem("receipt", 2, new DateTime(2026, 3, 31), "Cafe", 10m, "NZD", "dining"),
            new SourceItem("receipt", 3, new DateTime(2025, 9, 1), "Paper Co", 20m, "AUD", "office"),
            new SourceItem("receipt", 4, new DateTime(2026, 4, 1), "Next year", 999m, "NZD", "office"),   // outside the year
            new SourceItem("bill", 5, new DateTime(2025, 5, 1), "Spark", 80m, "NZD", "internet"),
        };
        var p = Build(items, new() { [("bill", 5)] = "Office & supplies" }, categories);
        Assert.Equal(4, p.Items.Count);
        Assert.Equal(new[] { "AUD", "NZD" }, p.Totals.Select(t => t.Currency));
        var nzd = p.Totals.Single(t => t.Currency == "NZD");
        Assert.Equal(130m, nzd.Total);
        Assert.Equal(120m, nzd.DeductibleTotal);
        Assert.Equal(120m, nzd.ByCategory.Single(c => c.Category == "Office & supplies").Total);
        Assert.Equal(10m, nzd.ByCategory.Single(c => c.Category == "Meals & entertainment").Total);
        Assert.Equal(20m, p.Totals.Single(t => t.Currency == "AUD").Total);
        Assert.True(p.Items.Single(i => i.SourceId == 5).Overridden);
    }

    [Fact]
    public void A_removed_category_falls_back_to_other()
    {
        var items = new[] { new SourceItem("receipt", 1, new DateTime(2025, 5, 1), "Fuel", 50m, "NZD", "fuel") };
        var p = Build(items, categories: new[] { new TaxCategory("Other", false) });
        Assert.Equal("Other", p.Items[0].Category);
    }

    [Fact]
    public void Items_entered_here_keep_their_own_category()
    {
        var p = Build(new[] { new SourceItem("manual", 1, new DateTime(2025, 5, 1), "Accountant", 300m, "NZD", "Office & supplies"),
                              new SourceItem("manual", 2, new DateTime(2025, 5, 2), "Mystery", 5m, "NZD", "Gone") });
        Assert.Equal("Office & supplies", p.Items.Single(i => i.SourceId == 1).Category);
        Assert.Equal("Other", p.Items.Single(i => i.SourceId == 2).Category);
    }

    [Fact]
    public void Pdf_html_is_sanitised_and_pinned_with_a_no_network_policy()
    {
        var html = PdfRenderer.SanitizeHtmlForRender("<html><head><title>x</title></head><body><script>alert(1)</script><img src=\"http://169.254.169.254/\"><p>ok</p></body></html>");
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("169.254", html);
        Assert.Contains("Content-Security-Policy", html);
        Assert.Contains("<p>ok</p>", html);
    }

    [Fact]
    public void Summary_html_says_it_is_not_tax_advice_and_escapes_names()
    {
        var p = Build(new[] { new SourceItem("receipt", 1, new DateTime(2025, 5, 1), "<b>Shop</b>", 5m, "NZD", "other") });
        var html = TaxPackController.SummaryHtml(p, new[] { new SourceStatus("bill", "money-manager", "Money Manager", "not-set-up", "Money Manager has no <bills> yet") });
        Assert.Contains(TaxPackController.Disclaimer, html);
        Assert.Contains("&lt;b&gt;Shop&lt;/b&gt;", html);
        Assert.Contains("Deductible subtotal", html);
        Assert.Contains("Money Manager has no &lt;bills&gt; yet", html);
        Assert.DoesNotContain("<b>", html);
    }
}

public class TaxPackApiTests : IClassFixture<LocalTestApp>
{
    private readonly LocalTestApp _app;
    public TaxPackApiTests(LocalTestApp app) => _app = app;

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    /// <summary>Money Manager's real tables (money-manager/backend/MoneyManager.Api/Data/SchemaStatements.cs) and its owner.</summary>
    private void MoneyManagerFixture(string ownerId)
    {
        var db = _app.SiblingDb("money-manager");
        if (File.Exists(db)) return;
        TestApp.Exec(db, @"CREATE TABLE ""Users"" (""Id"" TEXT NOT NULL PRIMARY KEY, ""Email"" TEXT NOT NULL, ""Name"" TEXT NOT NULL);
            CREATE TABLE ""Receipts"" (""Id"" INTEGER PRIMARY KEY AUTOINCREMENT, ""UserId"" TEXT NOT NULL, ""Merchant"" TEXT, ""PurchaseDate"" TEXT, ""Currency"" TEXT, ""Total"" REAL, ""Tax"" REAL, ""PaymentMethod"" TEXT, ""Category"" TEXT, ""ItemsJson"" TEXT, ""ImageData"" TEXT, ""CreatedAt"" TEXT);
            CREATE TABLE ""Bills"" (""Id"" INTEGER PRIMARY KEY AUTOINCREMENT, ""UserId"" TEXT NOT NULL, ""Biller"" TEXT, ""Category"" TEXT, ""Amount"" REAL, ""Currency"" TEXT, ""DueDate"" TEXT, ""Recurring"" TEXT, ""Notes"" TEXT, ""CreatedAt"" TEXT);");
        TestApp.Exec(db, @"INSERT INTO ""Users"" VALUES ($o, 'owner@local.invalid', 'Owner'), ('someone-else', 'x@example.com', 'X')", ("$o", ownerId));
        TestApp.Exec(db, @"INSERT INTO ""Receipts"" (""UserId"", ""Merchant"", ""PurchaseDate"", ""Currency"", ""Total"", ""Category"") VALUES
            ($o, 'Warehouse Stationery', '2025-05-02', 'NZD', 40.0, 'office'),
            ($o, 'Netflix', '2025-06-05', 'NZD', 15.99, 'entertainment'),
            ('someone-else', 'Not mine', '2025-06-06', 'NZD', 999.0, 'office')", ("$o", ownerId));
        TestApp.Exec(db, @"INSERT INTO ""Bills"" (""UserId"", ""Biller"", ""Category"", ""Amount"", ""Currency"", ""DueDate"") VALUES
            ($o, 'Spark', 'internet', 80.0, 'NZD', '2025-07-20'), ($o, 'Outside', 'internet', 80.0, 'NZD', '2026-04-01')", ("$o", ownerId));
    }

    /// <summary>The Subscriptions app's tables (subscriptions/backend/Subscriptions.Api/Data/AppSchema.cs).</summary>
    private void SubscriptionsFixture(string ownerId)
    {
        var db = _app.SiblingDb("subscriptions");
        if (File.Exists(db)) return;
        TestApp.Exec(db, @"CREATE TABLE ""Users"" (""Id"" TEXT NOT NULL PRIMARY KEY, ""Email"" TEXT NOT NULL, ""Name"" TEXT NOT NULL);
            CREATE TABLE ""Subscriptions"" (""Id"" INTEGER PRIMARY KEY AUTOINCREMENT, ""UserId"" TEXT NOT NULL, ""Name"" TEXT NOT NULL, ""MerchantKey"" TEXT, ""Category"" TEXT, ""Cadence"" TEXT NOT NULL, ""Amount"" REAL, ""Currency"" TEXT, ""Status"" TEXT NOT NULL DEFAULT 'active');
            CREATE TABLE ""SubscriptionCharges"" (""Id"" INTEGER PRIMARY KEY AUTOINCREMENT, ""UserId"" TEXT NOT NULL, ""SubscriptionId"" INTEGER NOT NULL, ""ChargeDate"" TEXT NOT NULL, ""Amount"" REAL NOT NULL, ""Currency"" TEXT, ""CreatedAt"" TEXT);");
        TestApp.Exec(db, @"INSERT INTO ""Users"" VALUES ('sub-owner', 'owner@local.invalid', 'Owner')");
        TestApp.Exec(db, @"INSERT INTO ""Subscriptions"" (""UserId"", ""Name"", ""Category"", ""Cadence"", ""Amount"", ""Currency"") VALUES ('sub-owner', 'Netflix', 'video', 'monthly', 15.99, 'NZD')");
        TestApp.Exec(db, @"INSERT INTO ""SubscriptionCharges"" (""UserId"", ""SubscriptionId"", ""ChargeDate"", ""Amount"", ""Currency"") VALUES
            ('sub-owner', 1, '2025-06-05', 15.99, 'NZD'), ('sub-owner', 1, '2025-07-05', 15.99, 'NZD'), ('sub-owner', 1, '2025-08-05', 15.99, 'NZD')");
    }

    [Fact]
    public async Task Settings_default_to_1_April_and_presets_and_custom_dates_save()
    {
        var (client, _, _) = await _app.SignInAsync();
        var s = await JsonAsync(await client.GetAsync("/api/tax-pack/settings"));
        Assert.Equal("nz", s.GetProperty("preset").GetString());
        Assert.Equal(4, s.GetProperty("startMonth").GetInt32());
        Assert.False(s.GetProperty("aiAvailable").GetBoolean());

        var uk = await JsonAsync(await client.PutAsJsonAsync("/api/tax-pack/settings", new { preset = "uk" }));
        Assert.Equal(6, uk.GetProperty("startDay").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/tax-pack/settings", new { preset = "custom", startMonth = 2, startDay = 29 })).StatusCode);
        var custom = await JsonAsync(await client.PutAsJsonAsync("/api/tax-pack/settings", new { preset = "custom", startMonth = 10, startDay = 1 }));
        Assert.Equal(10, custom.GetProperty("startMonth").GetInt32());

        var (other, _, _) = await _app.SignInAsync();
        Assert.Equal("nz", (await JsonAsync(await other.GetAsync("/api/tax-pack/settings"))).GetProperty("preset").GetString());
    }

    [Fact]
    public async Task The_owner_gets_money_manager_and_subscriptions_records_read_only_with_duplicates_removed()
    {
        var owner = await _app.OwnerAsync();
        MoneyManagerFixture(owner.UserId);
        SubscriptionsFixture(owner.UserId);
        var mmBefore = File.ReadAllBytes(_app.SiblingDb("money-manager"));
        var client = owner.Client;
        await JsonAsync(await client.PutAsJsonAsync("/api/tax-pack/settings", new { preset = "nz" }));

        var pack = await JsonAsync(await client.GetAsync("/api/tax-pack/years/2025"));
        Assert.Equal("2025–26", pack.GetProperty("year").GetProperty("label").GetString());
        Assert.Equal(1, pack.GetProperty("duplicatesSkipped").GetInt32());   // the Netflix receipt and charge on 5 June
        var sources = pack.GetProperty("sources").EnumerateArray().ToDictionary(s => s.GetProperty("source").GetString()!, s => (s.GetProperty("found").GetInt32(), s.GetProperty("included").GetInt32()));
        Assert.Equal((2, 2), sources["receipt"]);
        Assert.Equal((1, 1), sources["bill"]);
        Assert.Equal((3, 2), sources["subscription"]);
        Assert.All(pack.GetProperty("sourceStatus").EnumerateArray(), s => Assert.Equal("ok", s.GetProperty("state").GetString()));
        var items = pack.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(5, items.Count);
        Assert.DoesNotContain(items, i => i.GetProperty("merchant").GetString() == "Not mine");
        var nzd = Assert.Single(pack.GetProperty("totals").EnumerateArray().ToList());
        Assert.Equal(167.97m, nzd.GetProperty("total").GetDecimal());
        Assert.Contains(TaxPackController.Disclaimer, pack.GetProperty("disclaimer").GetString());

        // Mark Office deductible and file the Spark bill under it.
        var settings = await JsonAsync(await client.GetAsync("/api/tax-pack/settings"));
        var cats = settings.GetProperty("categories").EnumerateArray().Select(c => new { name = c.GetProperty("name").GetString(), deductible = c.GetProperty("name").GetString() == "Office & supplies" }).ToList();
        await JsonAsync(await client.PutAsJsonAsync("/api/tax-pack/settings", new { categories = cats }));
        var billId = items.Single(i => i.GetProperty("source").GetString() == "bill").GetProperty("sourceId").GetInt32();
        await JsonAsync(await client.PutAsJsonAsync($"/api/tax-pack/items/bill/{billId}", new { category = "Office & supplies" }));
        var after = await JsonAsync(await client.GetAsync("/api/tax-pack/years/2025"));
        Assert.Equal(120m, after.GetProperty("totals")[0].GetProperty("deductibleTotal").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/tax-pack/items/bill/{billId}", new { category = "Nope" })).StatusCode);

        // Renaming a category carries the item with it.
        var renamed = cats.Select(c => c.name == "Office & supplies" ? new { name = (string?)"Office", deductible = true } : new { c.name, c.deductible }).ToList();
        await JsonAsync(await client.PutAsJsonAsync("/api/tax-pack/settings", new { categories = renamed, renames = new Dictionary<string, string> { ["Office & supplies"] = "Office" } }));
        var afterRename = await JsonAsync(await client.GetAsync("/api/tax-pack/years/2025"));
        Assert.Equal("Office", afterRename.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("sourceId").GetInt32() == billId && i.GetProperty("source").GetString() == "bill").GetProperty("category").GetString());

        var csv = await client.GetAsync("/api/tax-pack/years/2025/csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var text = await csv.Content.ReadAsStringAsync();
        Assert.StartsWith("date,merchant,amount,currency,category,deductible,source,source_category", text);
        Assert.Contains("2025-07-20,Spark,80.00,NZD,Office,yes,bill,internet", text);

        // The other apps' databases were only read.
        Assert.Equal(mmBefore, File.ReadAllBytes(_app.SiblingDb("money-manager")));

        // Someone else sees none of the other apps' records and can't file them.
        var (other, _, _) = await _app.SignInAsync();
        var theirs = await JsonAsync(await other.GetAsync("/api/tax-pack/years/2025"));
        Assert.Empty(theirs.GetProperty("items").EnumerateArray());
        Assert.Contains(theirs.GetProperty("sourceStatus").EnumerateArray(), s => s.GetProperty("state").GetString() == "not-shared");
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"/api/tax-pack/items/bill/{billId}", new { category = "Other" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync("/api/tax-pack/items/nothing/1", new { category = "Other" })).StatusCode);
    }

    [Fact]
    public async Task Items_entered_here_crud_and_other_users_get_404()
    {
        var (client, _, _) = await _app.SignInAsync();
        var created = await JsonAsync(await client.PostAsJsonAsync("/api/tax-pack/manual", new { date = "2025-09-01", merchant = "Accountant", amount = 300, currency = "nzd", category = "Office & supplies", notes = "Annual return" }));
        var id = created.GetProperty("id").GetInt32();
        Assert.Equal("NZD", created.GetProperty("currency").GetString());
        var updated = await JsonAsync(await client.PutAsJsonAsync($"/api/tax-pack/manual/{id}", new { amount = 320.5 }));
        Assert.Equal(320.5m, updated.GetProperty("amount").GetDecimal());
        Assert.Equal("Accountant", updated.GetProperty("merchant").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/tax-pack/manual", new { date = "2025-13-01", merchant = "X", amount = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/tax-pack/manual", new { date = "2025-10-01", merchant = "X", amount = -1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/tax-pack/manual", new { date = "2025-10-01", merchant = "X", amount = 1, category = "Nope" })).StatusCode);

        var pack = await JsonAsync(await client.GetAsync("/api/tax-pack/years/2025"));
        var item = Assert.Single(pack.GetProperty("items").EnumerateArray().ToList());
        Assert.Equal("manual", item.GetProperty("source").GetString());
        Assert.Equal("Office & supplies", item.GetProperty("category").GetString());
        await JsonAsync(await client.PutAsJsonAsync($"/api/tax-pack/items/manual/{id}", new { category = "Other" }));

        var (other, _, _) = await _app.SignInAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/tax-pack/manual/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"/api/tax-pack/manual/{id}", new { merchant = "Mine" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/tax-pack/manual/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"/api/tax-pack/items/manual/{id}", new { category = "Other" })).StatusCode);
        Assert.Empty((await JsonAsync(await other.GetAsync("/api/tax-pack/manual"))).EnumerateArray());

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/tax-pack/manual/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/tax-pack/manual/{id}")).StatusCode);
    }

    [Fact]
    public async Task Every_endpoint_needs_a_session_and_the_ai_note_says_ai_is_not_set_up()
    {
        var anon = _app.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/tax-pack/years/2025")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/tax-pack/manual")).StatusCode);
        var (client, _, _) = await _app.SignInAsync();
        var r = await client.PostAsync("/api/tax-pack/note", null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Contains("AI isn't set up", await r.Content.ReadAsStringAsync());
    }
}

/// <summary>Other apps that aren't set up: no database, no table, or a missing column.</summary>
public class TaxPackMissingSourcesTests : IClassFixture<LocalTestApp>
{
    private readonly LocalTestApp _app;
    public TaxPackMissingSourcesTests(LocalTestApp app) => _app = app;

    [Fact]
    public async Task Missing_databases_tables_and_columns_read_as_not_set_up()
    {
        var owner = await _app.OwnerAsync();
        async Task<Dictionary<string, string>> States()
        {
            var r = await owner.Client.GetAsync("/api/tax-pack/years/2025");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("sourceStatus").EnumerateArray().ToDictionary(s => s.GetProperty("source").GetString()!, s => s.GetProperty("state").GetString()!);
        }
        // No databases at all.
        var none = await States();
        Assert.Equal("not-set-up", none["receipt"]);
        Assert.Equal("not-set-up", none["subscription"]);
        Assert.Equal("ok", none["manual"]);

        // Money Manager exists with receipts but an old Bills table missing a column; Subscriptions has no tables.
        var mm = _app.SiblingDb("money-manager");
        TestApp.Exec(mm, @"CREATE TABLE ""Users"" (""Id"" TEXT, ""Email"" TEXT); INSERT INTO ""Users"" VALUES ('o', 'owner@local.invalid');
            CREATE TABLE ""Receipts"" (""Id"" INTEGER PRIMARY KEY, ""UserId"" TEXT, ""Merchant"" TEXT, ""PurchaseDate"" TEXT, ""Currency"" TEXT, ""Total"" REAL, ""Category"" TEXT);
            CREATE TABLE ""Bills"" (""Id"" INTEGER PRIMARY KEY, ""UserId"" TEXT, ""Biller"" TEXT, ""DueDate"" TEXT, ""Amount"" REAL);");
        TestApp.Exec(_app.SiblingDb("subscriptions"), @"CREATE TABLE ""Users"" (""Id"" TEXT, ""Email"" TEXT)");
        var some = await States();
        Assert.Equal("ok", some["receipt"]);
        Assert.Equal("not-set-up", some["bill"]);
        Assert.Equal("not-set-up", some["subscription"]);
    }

    [Fact]
    public async Task The_pdf_summary_is_made_with_the_browser_on_this_computer()
    {
        var (client, _, _) = await _app.SignInAsync();
        await client.PostAsJsonAsync("/api/tax-pack/manual", new { date = "2025-09-01", merchant = "Accountant <b>&</b>", amount = 300, currency = "NZD" });
        var r = await client.GetAsync("/api/tax-pack/years/2025/pdf");
        if (new PdfRenderer(new ConfigurationBuilder().Build()).BrowserPath() == null)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
            return;
        }
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/pdf", r.Content.Headers.ContentType?.MediaType);
        var bytes = await r.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
    }
}
