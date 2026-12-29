using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AiUsage.Api.Controllers;
using AiUsage.Api.Features;

namespace AiUsage.Api.Tests;

public class PricingTests
{
    [Theory]
    [InlineData("claude-sonnet-5-6", 2.00, 10.00)]
    [InlineData("claude-opus-5-6", 4.00, 20.00)]
    [InlineData("claude-opus-5", 5.00, 25.00)]
    [InlineData("anthropic.claude-haiku-5-5-v1:0", 0.10, 0.50)]
    [InlineData("claude-fable-5-2", 8.00, 40.00)]
    [InlineData("gpt-4o-mini-2024-07-18", 0.15, 0.60)]
    [InlineData("gpt-4o", 2.50, 10.00)]
    public void Longest_known_name_wins(string model, double input, double output)
    {
        var p = ModelPricing.Lookup(model, null);
        Assert.NotNull(p);
        Assert.Equal((decimal)input, p!.InputPerMillion);
        Assert.Equal((decimal)output, p.OutputPerMillion);
    }

    [Fact]
    public void Unknown_models_are_unpriced_local_models_are_free_and_own_prices_win()
    {
        Assert.Null(ModelPricing.Lookup("my-deployment", "Azure"));
        Assert.Equal(0m, ModelPricing.Lookup("llama3.2", "Ollama")!.InputPerMillion);
        var own = new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase) { ["my-deployment"] = new(1m, 2m), ["gpt-4o"] = new(1m, 1m) };
        Assert.Equal(2m, ModelPricing.Lookup("my-deployment", "Azure", own)!.OutputPerMillion);
        Assert.Equal(1m, ModelPricing.Lookup("gpt-4o", "OpenAI", own)!.OutputPerMillion);
    }

    [Fact]
    public void Estimates_use_the_split_when_known_and_blend_otherwise()
    {
        var price = new ModelPrice(2m, 10m);
        Assert.Equal(0.012m, ModelPricing.Estimate(price, 2000, 1000, 1000));
        Assert.Equal(0.012m, ModelPricing.Estimate(price, 2000, 0, 0));          // blended 6 per million
        Assert.Equal(0.022m, ModelPricing.Estimate(price, 3000, 1000, 1000));   // the rest of the total counts as output
        Assert.Equal(0m, ModelPricing.Estimate(null, 5000, 0, 0));
    }
}

public class AggregatorTests
{
    private static UsageRow Row(string app, string day, string model, long total, int calls = 1, string? provider = "OpenAI") =>
        new() { App = app, Day = day, Model = model, Provider = provider, TotalTokens = total, Calls = calls, Feature = "x" };

    [Fact]
    public void Totals_breakdowns_and_every_day_in_the_range()
    {
        var agg = new UsageAggregator();
        var rows = new[] { Row("a", "2026-12-01", "gpt-4o", 1_000_000), Row("b", "2026-12-03", "gpt-4o-mini", 1_000_000, 2), Row("b", "2026-12-03", "mystery", 500) };
        var t = agg.Totals(rows);
        Assert.Equal(4, t.Calls);
        Assert.Equal(6.25m + 0.375m, t.CostUsd);
        Assert.Equal(1, t.UnpricedCalls);
        var days = agg.ByDay(rows, new DateTime(2026, 12, 1), new DateTime(2026, 12, 4));
        Assert.Equal(new[] { "2026-12-01", "2026-12-02", "2026-12-03", "2026-12-04" }, days.Select(d => d.Key));
        Assert.Equal(0, days[1].Calls);
        var byApp = agg.By(rows, r => r.App);
        Assert.Equal("b", byApp[0].Key);
        Assert.Equal("OpenAI · gpt-4o", UsageAggregator.ModelKey(rows[0]));
        Assert.Equal("unknown · default", UsageAggregator.ModelKey(new UsageRow()));
    }

    [Fact]
    public void Date_ranges_and_csv_cells()
    {
        var today = new DateTime(2026, 12, 29);
        Assert.Equal((new DateTime(2026, 11, 30), today), UsageController.Range(null, null, 30, today));
        Assert.Equal((today, today), UsageController.Range(null, null, 0, today));
        Assert.Null(UsageController.Range("2026-12-10", "2026-12-01", null, today));
        Assert.Null(UsageController.Range("2025-01-01", "2026-12-01", null, today));
        Assert.Equal("'=cmd()", UsageController.Cell("=cmd()"));
        Assert.Equal("\"a,b\"", UsageController.Cell("a,b"));
    }
}

/// <summary>Usage read from fixture databases of other apps, as Atrium lays them out.</summary>
public class UsageApiTests : IClassFixture<LocalTestApp>
{
    private readonly LocalTestApp _app;
    public UsageApiTests(LocalTestApp app) => _app = app;

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static readonly string Today = DateTime.UtcNow.ToString("yyyy-MM-dd");
    private static readonly string Yesterday = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd");

    private void Fixtures()
    {
        // A generated app (money-manager): EF's PromptTrace table, total tokens only, EF's datetime text.
        var mm = _app.SiblingDb("money-manager");
        if (File.Exists(mm)) return;
        TestApp.Exec(mm, @"CREATE TABLE ""Users"" (""Id"" TEXT NOT NULL PRIMARY KEY, ""Email"" TEXT NOT NULL);
            CREATE TABLE ""PromptTraces"" (""Id"" TEXT NOT NULL PRIMARY KEY, ""UserId"" TEXT NOT NULL, ""OrganizationId"" TEXT NULL, ""PromptId"" TEXT NULL, ""PromptName"" TEXT NOT NULL,
                ""Source"" TEXT NOT NULL, ""ApiKeyId"" INTEGER NULL, ""Model"" TEXT NOT NULL, ""Provider"" TEXT NULL, ""Status"" TEXT NOT NULL, ""ErrorMessage"" TEXT NULL,
                ""InputTokens"" INTEGER NOT NULL, ""OutputTokens"" INTEGER NOT NULL, ""TotalTokens"" INTEGER NOT NULL, ""CostUsd"" TEXT NOT NULL, ""LatencyMs"" INTEGER NOT NULL,
                ""FellBackFrom"" TEXT NULL, ""RetryCount"" INTEGER NOT NULL, ""InputPreview"" TEXT NULL, ""OutputPreview"" TEXT NULL, ""CreatedAt"" TEXT NOT NULL);
            INSERT INTO ""Users"" VALUES ('mm-owner', 'owner@local.invalid'), ('mm-other', 'x@example.com');");
        void Trace(string id, string user, string op, string model, string provider, long total, string day) =>
            TestApp.Exec(mm, @"INSERT INTO ""PromptTraces"" (""Id"", ""UserId"", ""PromptName"", ""Source"", ""Model"", ""Provider"", ""Status"", ""InputTokens"", ""OutputTokens"", ""TotalTokens"", ""CostUsd"", ""LatencyMs"", ""RetryCount"", ""CreatedAt"")
                VALUES ($id, $u, $op, 'ai', $m, $p, 'ok', 0, 0, $t, '0.0', 900, 0, $c)",
                ("$id", id), ("$u", user), ("$op", op), ("$m", model), ("$p", provider), ("$t", total), ("$c", $"{day} 10:15:00.1234567"));
        Trace("1", "mm-owner", "receipt-scan", "gpt-4o", "Azure", 1_000_000, Today);
        Trace("2", "mm-owner", "receipt-scan", "gpt-4o", "Azure", 1_000_000, Yesterday);
        Trace("3", "mm-other", "receipt-scan", "gpt-4o", "Azure", 9_000_000, Today);           // someone else's
        Trace("4", "mm-owner", "bill-scan", "gpt-4o", "Azure", 5_000, "2020-01-01");          // outside the range

        // A newer hand-built app (subscriptions): its AiText table, with the input/output split.
        var subs = _app.SiblingDb("subscriptions");
        TestApp.Exec(subs, @"CREATE TABLE ""Users"" (""Id"" TEXT, ""Email"" TEXT); INSERT INTO ""Users"" VALUES ('s-owner', 'owner@local.invalid');
            CREATE TABLE ""PromptTraces"" (""Id"" TEXT NOT NULL PRIMARY KEY, ""UserId"" TEXT NOT NULL, ""PromptName"" TEXT NOT NULL DEFAULT '', ""Source"" TEXT NOT NULL DEFAULT 'ai',
                ""Model"" TEXT NOT NULL DEFAULT '', ""Provider"" TEXT NULL, ""Status"" TEXT NOT NULL DEFAULT 'ok', ""InputTokens"" INTEGER NOT NULL DEFAULT 0, ""OutputTokens"" INTEGER NOT NULL DEFAULT 0,
                ""TotalTokens"" INTEGER NOT NULL DEFAULT 0, ""LatencyMs"" INTEGER NOT NULL DEFAULT 0, ""CreatedAt"" TEXT NOT NULL);");
        TestApp.Exec(subs, @"INSERT INTO ""PromptTraces"" (""Id"", ""UserId"", ""PromptName"", ""Model"", ""Provider"", ""InputTokens"", ""OutputTokens"", ""TotalTokens"", ""CreatedAt"")
            VALUES ('a', 's-owner', 'subscriptions.tidy-names', 'claude-sonnet-5-6', 'Claude', 1000000, 100000, 1100000, $c)", ("$c", $"{Today} 08:00:00.0000000"));

        // A hand-built app that records nothing, and one never opened.
        TestApp.Exec(_app.SiblingDb("wardrobe-manager"), @"CREATE TABLE ""Users"" (""Id"" TEXT, ""Email"" TEXT); CREATE TABLE ""WardrobeItems"" (""Id"" INTEGER)");
        Directory.CreateDirectory(Path.Combine(_app.DataRoot, "pdf-services"));
    }

    [Fact]
    public async Task The_owner_sees_every_apps_usage_by_day_app_model_and_provider()
    {
        Fixtures();
        var owner = await _app.OwnerAsync();
        var mmBefore = File.ReadAllBytes(_app.SiblingDb("money-manager"));
        var r = await JsonAsync(await owner.Client.GetAsync("/api/usage?days=7"));
        Assert.True(r.GetProperty("sharesOtherApps").GetBoolean());
        Assert.Contains("estimates", r.GetProperty("note").GetString());

        var apps = r.GetProperty("apps").EnumerateArray().ToDictionary(a => a.GetProperty("slug").GetString()!, a => a);
        Assert.Equal("ok", apps["money-manager"].GetProperty("state").GetString());
        Assert.Equal(2, apps["money-manager"].GetProperty("calls").GetInt32());
        Assert.Equal("Money Manager", apps["money-manager"].GetProperty("title").GetString());
        Assert.Equal("ok", apps["subscriptions"].GetProperty("state").GetString());
        Assert.Equal("no-usage-table", apps["wardrobe-manager"].GetProperty("state").GetString());
        Assert.Equal("Doesn't record AI usage.", apps["wardrobe-manager"].GetProperty("note").GetString());
        Assert.Equal("not-set-up", apps["pdf-services"].GetProperty("state").GetString());
        Assert.False(apps.ContainsKey("ai-usage"));

        var t = r.GetProperty("totals");
        Assert.Equal(3, t.GetProperty("calls").GetInt32());
        Assert.Equal(3_100_000, t.GetProperty("totalTokens").GetInt64());
        // money-manager: 2M gpt-4o tokens blended at 6.25/M = 12.50; subscriptions: 1M in at 2 + 0.1M out at 10 = 3.00.
        Assert.Equal(15.5m, t.GetProperty("costUsd").GetDecimal());

        var byDay = r.GetProperty("byDay").EnumerateArray().ToList();
        Assert.Equal(7, byDay.Count);
        Assert.Equal(2_100_000, byDay.Single(d => d.GetProperty("key").GetString() == Today).GetProperty("totalTokens").GetInt64());
        var byApp = r.GetProperty("byApp").EnumerateArray().ToList();
        Assert.Equal("money-manager", byApp[0].GetProperty("key").GetString());
        Assert.Equal("Money Manager", byApp[0].GetProperty("label").GetString());
        Assert.Contains(r.GetProperty("byModel").EnumerateArray(), m => m.GetProperty("key").GetString() == "Claude · claude-sonnet-5-6");
        Assert.Contains(r.GetProperty("byProvider").EnumerateArray(), m => m.GetProperty("key").GetString() == "Azure");
        Assert.Contains(r.GetProperty("byFeature").EnumerateArray(), m => m.GetProperty("label").GetString() == "Subscriptions · subscriptions.tidy-names");

        var csv = await owner.Client.GetAsync("/api/usage/csv?days=7");
        var text = await csv.Content.ReadAsStringAsync();
        Assert.StartsWith("date,app,feature,provider,model,calls,input_tokens,output_tokens,total_tokens,estimated_cost_usd", text);
        Assert.Contains($"{Today},Subscriptions,subscriptions.tidy-names,Claude,claude-sonnet-5-6,1,1000000,100000,1100000,3", text);
        Assert.Equal(4, text.Trim().Split('\n').Length);

        // Read-only: the other app's database is unchanged.
        Assert.Equal(mmBefore, File.ReadAllBytes(_app.SiblingDb("money-manager")));

        // Someone who isn't Atrium's owner sees none of it.
        var (other, _, _) = await _app.SignInAsync();
        var theirs = await JsonAsync(await other.GetAsync("/api/usage?days=7"));
        Assert.False(theirs.GetProperty("sharesOtherApps").GetBoolean());
        Assert.Equal(0, theirs.GetProperty("totals").GetProperty("calls").GetInt32());
        Assert.Empty(theirs.GetProperty("apps").EnumerateArray());
    }

    [Fact]
    public async Task Own_prices_crud_change_the_estimate_and_other_users_get_404()
    {
        Fixtures();
        var owner = await _app.OwnerAsync();
        var created = await JsonAsync(await owner.Client.PostAsJsonAsync("/api/usage/prices", new { model = "gpt-4o", inputPerMillion = 1, outputPerMillion = 1, notes = "our Azure deal" }));
        var id = created.GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.PostAsJsonAsync("/api/usage/prices", new { model = "GPT-4o", inputPerMillion = 1, outputPerMillion = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.PostAsJsonAsync("/api/usage/prices", new { model = "x", inputPerMillion = -1, outputPerMillion = 1 })).StatusCode);
        var withOwn = await JsonAsync(await owner.Client.GetAsync("/api/usage?days=7"));
        Assert.Equal(2m + 3m, withOwn.GetProperty("totals").GetProperty("costUsd").GetDecimal());

        var updated = await JsonAsync(await owner.Client.PutAsJsonAsync($"/api/usage/prices/{id}", new { outputPerMillion = 3 }));
        Assert.Equal(3m, updated.GetProperty("outputPerMillion").GetDecimal());
        Assert.Equal(1m, updated.GetProperty("inputPerMillion").GetDecimal());
        var prices = await JsonAsync(await owner.Client.GetAsync("/api/usage/prices"));
        Assert.Single(prices.GetProperty("own").EnumerateArray());
        Assert.Contains(prices.GetProperty("builtIn").EnumerateArray(), p => p.GetProperty("model").GetString() == "claude-opus-5-6");

        var (other, _, _) = await _app.SignInAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/usage/prices/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"/api/usage/prices/{id}", new { model = "mine" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/usage/prices/{id}")).StatusCode);
        Assert.Empty((await JsonAsync(await other.GetAsync("/api/usage/prices"))).GetProperty("own").EnumerateArray());

        Assert.Equal(HttpStatusCode.OK, (await owner.Client.DeleteAsync($"/api/usage/prices/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Client.GetAsync($"/api/usage/prices/{id}")).StatusCode);
    }

    [Fact]
    public async Task Needs_a_session_and_validates_the_range()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.Client().GetAsync("/api/usage")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.Client().GetAsync("/api/usage/prices")).StatusCode);
        var owner = await _app.OwnerAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.GetAsync("/api/usage?from=2026-12-10&to=2026-01-01")).StatusCode);
    }
}

/// <summary>No other apps at all (a fresh Atrium).</summary>
public class UsageEmptyTests : IClassFixture<LocalTestApp>
{
    private readonly LocalTestApp _app;
    public UsageEmptyTests(LocalTestApp app) => _app = app;

    [Fact]
    public async Task Works_with_no_other_apps()
    {
        var owner = await _app.OwnerAsync();
        var r = await owner.Client.GetAsync("/api/usage");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        Assert.Empty(doc.RootElement.GetProperty("apps").EnumerateArray());
        Assert.Equal(30, doc.RootElement.GetProperty("byDay").GetArrayLength());
    }
}
