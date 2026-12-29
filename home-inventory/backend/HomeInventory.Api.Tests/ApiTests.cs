using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace HomeInventory.Api.Tests;

[Collection("app")]
public class ApiTests
{
    private readonly AppFactory _app;
    public ApiTests(AppFactory app) => _app = app;

    private string MoneyDb => Path.Combine(_app.SiblingDir("money-manager"), "app.db");

    /// <summary>A Money Manager database shaped like its real one (Data/SchemaStatements.cs), for one person.</summary>
    private void MakeMoneyManager(string email, bool withTables = true)
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(MoneyDb)) File.Delete(MoneyDb);
        using var conn = new SqliteConnection($"Data Source={MoneyDb};Pooling=False");
        conn.Open();
        using var c = conn.CreateCommand();
        c.CommandText = """
            CREATE TABLE Users (Id TEXT PRIMARY KEY, Email TEXT NOT NULL, Name TEXT);
            INSERT INTO Users VALUES ('mm-owner', $email, 'Owner'), ('mm-someone-else', 'else@example.test', 'Else');
            """;
        c.Parameters.AddWithValue("$email", email);
        c.ExecuteNonQuery();
        if (!withTables) return;
        c.CommandText = """
            CREATE TABLE Receipts ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "UserId" TEXT NOT NULL, "Merchant" TEXT, "PurchaseDate" TEXT, "Currency" TEXT, "Total" REAL, "Tax" REAL, "PaymentMethod" TEXT, "Category" TEXT, "ItemsJson" TEXT, "ImageData" TEXT, "CreatedAt" TEXT);
            CREATE TABLE Warranties ("Id" INTEGER PRIMARY KEY AUTOINCREMENT, "UserId" TEXT NOT NULL, "Product" TEXT, "Brand" TEXT, "Retailer" TEXT, "PurchaseDate" TEXT, "WarrantyMonths" INTEGER, "ExpiryDate" TEXT, "Notes" TEXT, "ImageData" TEXT, "CreatedAt" TEXT);
            INSERT INTO Receipts (UserId, Merchant, PurchaseDate, Currency, Total, ItemsJson) VALUES
              ('mm-owner', 'Noel Leeming', '2026-08-02', 'NZD', 1299, '[{"name":"Sony Bravia television","price":1299}]'),
              ('mm-someone-else', 'Noel Leeming', '2026-08-02', 'NZD', 1299, '[{"name":"Sony Bravia television","price":1299}]');
            INSERT INTO Warranties (UserId, Product, Brand, Retailer, PurchaseDate, ExpiryDate) VALUES
              ('mm-owner', 'Bravia television', 'Sony', 'Noel Leeming', '2026-08-02', '2028-08-02'),
              ('mm-someone-else', 'Bravia television', 'Sony', 'Noel Leeming', '2026-08-02', '2028-08-02');
            """;
        c.ExecuteNonQuery();
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    [Fact]
    public async Task Every_endpoint_needs_a_session()
    {
        var anon = _app.CreateClient();
        foreach (var url in new[] { "/api/inventory/rooms", "/api/inventory/items", "/api/inventory/summary", "/api/inventory/export/csv", "/api/inventory/items/1/image" })
            Assert.Contains((await anon.GetAsync(url)).StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
    }

    [Fact]
    public async Task Rooms_items_totals_and_exports()
    {
        var c = await _app.SignedInAsync();
        var room = await (await c.PostAsJsonAsync("/api/inventory/rooms", new { name = "Lounge" })).ReadJsonAsync();
        var rid = room.GetProperty("id").GetInt32();
        var tv = await (await c.PostAsJsonAsync("/api/inventory/items", new { roomId = rid, name = "Television", brand = "Sony", serialNumber = "SN-1", purchasePrice = 1299, purchaseCurrency = "nzd", purchaseDate = "2026-08-02", imageData = Json.Png })).ReadJsonAsync();
        Assert.Equal("NZD", tv.GetProperty("value").GetProperty("currency").GetString());
        var img = await c.GetAsync("/api" + tv.GetProperty("imageUrl").GetString());
        Assert.Equal("image/png", img.Content.Headers.ContentType?.MediaType);

        // Items ticked after photographing the room, saved together; the photo stays on the room.
        var bulk = await (await c.PostAsJsonAsync("/api/inventory/items/bulk", new
        {
            roomId = rid, roomImage = Json.Png,
            items = new object[] { new { name = "Sofa", estimatedValue = 1100, estimatedCurrency = "NZD", valueIsEstimate = true, quantity = 1 }, new { name = "Lamp", estimatedValue = 40, estimatedCurrency = "USD", valueIsEstimate = true, quantity = 2 } },
        })).ReadJsonAsync();
        Assert.Equal(2, bulk.GetProperty("added").GetInt32());

        var summary = await (await c.GetAsync("/api/inventory/summary")).ReadJsonAsync();
        Assert.Equal(3, summary.GetProperty("itemCount").GetInt32());
        Assert.Equal(2, summary.GetProperty("estimatedCount").GetInt32());
        var totals = summary.GetProperty("totals").EnumerateArray().ToDictionary(t => t.GetProperty("currency").GetString()!, t => t.GetProperty("total").GetDouble());
        Assert.Equal(2399, totals["NZD"]);
        Assert.Equal(80, totals["USD"]);
        var rooms = await (await c.GetAsync("/api/inventory/rooms")).ReadJsonAsync();
        Assert.NotNull(rooms[0].GetProperty("imageUrl").GetString());

        var csv = await c.GetAsync("/api/inventory/export/csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        var text = await csv.Content.ReadAsStringAsync();
        Assert.Contains("Lounge,Television", text);
        Assert.Contains("SN-1", text);

        var html = await c.GetAsync("/api/inventory/export/report?format=html&preparedBy=Sam");
        var page = await html.Content.ReadAsStringAsync();
        Assert.Contains("Home contents inventory", page);
        Assert.Contains("by Sam", page);
        Assert.Contains("data:image/png;base64", page);

        // Edit, then delete the room: its items stay, unassigned.
        var iid = tv.GetProperty("id").GetInt32();
        var edited = await (await c.PutAsJsonAsync($"/api/inventory/items/{iid}", new { roomId = rid, name = "Television 55in", purchasePrice = 1299, purchaseCurrency = "NZD", removeImage = true })).ReadJsonAsync();
        Assert.Equal("Television 55in", edited.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, edited.GetProperty("imageUrl").ValueKind);
        (await c.DeleteAsync($"/api/inventory/rooms/{rid}")).EnsureSuccessStatusCode();
        var items = await (await c.GetAsync("/api/inventory/items")).ReadJsonAsync();
        Assert.All(items.EnumerateArray(), i => Assert.Equal(JsonValueKind.Null, i.GetProperty("roomId").ValueKind));
        (await c.DeleteAsync($"/api/inventory/items/{iid}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/inventory/items/{iid}")).StatusCode);
    }

    [Fact]
    public async Task Another_users_records_are_404()
    {
        var owner = await _app.SignedInAsync();
        var other = await _app.SignedInAsync();
        var rid = (await (await owner.PostAsJsonAsync("/api/inventory/rooms", new { name = "Study" })).ReadJsonAsync()).GetProperty("id").GetInt32();
        var iid = (await (await owner.PostAsJsonAsync("/api/inventory/items", new { roomId = rid, name = "Laptop", imageData = Json.Png })).ReadJsonAsync()).GetProperty("id").GetInt32();

        var checks = new (string Method, string Url, object? Body)[]
        {
            ("PUT", $"/api/inventory/rooms/{rid}", new { name = "Mine" }), ("DELETE", $"/api/inventory/rooms/{rid}", null),
            ("GET", $"/api/inventory/rooms/{rid}/image", null), ("POST", $"/api/inventory/rooms/{rid}/scan", new { imageData = Json.Png }),
            ("GET", $"/api/inventory/items/{iid}", null), ("PUT", $"/api/inventory/items/{iid}", new { name = "Mine" }),
            ("DELETE", $"/api/inventory/items/{iid}", null), ("GET", $"/api/inventory/items/{iid}/image", null),
            ("GET", $"/api/inventory/items/{iid}/link-suggestions", null), ("PUT", $"/api/inventory/items/{iid}/links", new { receiptId = (int?)null }),
            ("POST", "/api/inventory/items/bulk", new { roomId = rid, items = new[] { new { name = "X" } } }),
        };
        foreach (var (method, url, body) in checks)
        {
            var req = new HttpRequestMessage(new HttpMethod(method), url) { Content = body is null ? null : JsonContent.Create(body) };
            Assert.True((await other.SendAsync(req)).StatusCode == HttpStatusCode.NotFound, $"{method} {url}");
        }
        // Putting an item in someone else's room is refused too.
        Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync("/api/inventory/items", new { roomId = rid, name = "Sneaky" })).StatusCode);
        Assert.Empty((await (await other.GetAsync("/api/inventory/items")).ReadJsonAsync()).EnumerateArray());
        Assert.Equal("Laptop", (await (await owner.GetAsync($"/api/inventory/items/{iid}")).ReadJsonAsync()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Receipts_and_warranties_come_read_only_from_Money_Manager()
    {
        var email = $"m{Guid.NewGuid():N}@example.test";
        var c = await _app.SignedInAsync(email);
        MakeMoneyManager(email);
        var before = Hash(MoneyDb);

        var iid = (await (await c.PostAsJsonAsync("/api/inventory/items", new { name = "Television", brand = "Sony", purchaseDate = "2026-08-02", purchasePrice = 1299, purchaseCurrency = "NZD" })).ReadJsonAsync()).GetProperty("id").GetInt32();
        var s = await (await c.GetAsync($"/api/inventory/items/{iid}/link-suggestions")).ReadJsonAsync();
        Assert.True(s.GetProperty("moneyManager").GetProperty("available").GetBoolean());
        var receipt = Assert.Single(s.GetProperty("receipts").EnumerateArray());   // only this person's receipt
        var warranty = Assert.Single(s.GetProperty("warranties").EnumerateArray());
        Assert.Contains("Noel Leeming", receipt.GetProperty("label").GetString());

        var linked = await (await c.PutAsJsonAsync($"/api/inventory/items/{iid}/links", new { receiptId = receipt.GetProperty("id").GetInt32(), warrantyId = warranty.GetProperty("id").GetInt32() })).ReadJsonAsync();
        Assert.Equal("Noel Leeming", linked.GetProperty("receipt").GetProperty("merchant").GetString());
        Assert.Equal("active", linked.GetProperty("warranty").GetProperty("status").GetString());

        // The other person's receipt (id 2) can't be linked.
        Assert.Equal(HttpStatusCode.NotFound, (await c.PutAsJsonAsync($"/api/inventory/items/{iid}/links", new { receiptId = 2 })).StatusCode);
        var csv = await (await c.GetAsync("/api/inventory/export/csv")).Content.ReadAsStringAsync();
        Assert.Contains("Noel Leeming 2026-08-02", csv);
        Assert.Equal(before, Hash(MoneyDb));   // never written

        // Money Manager without those tables, then not there at all: a note, and the rest still works.
        MakeMoneyManager(email, withTables: false);
        s = await (await c.GetAsync($"/api/inventory/items/{iid}/link-suggestions")).ReadJsonAsync();
        Assert.False(s.GetProperty("moneyManager").GetProperty("available").GetBoolean());
        Assert.Empty(s.GetProperty("receipts").EnumerateArray());
        SqliteConnection.ClearAllPools();
        File.Delete(MoneyDb);
        s = await (await c.GetAsync($"/api/inventory/items/{iid}/link-suggestions")).ReadJsonAsync();
        Assert.Contains("isn't set up", s.GetProperty("moneyManager").GetProperty("note").GetString());
        var item = await (await c.GetAsync($"/api/inventory/items/{iid}")).ReadJsonAsync();
        Assert.Equal(JsonValueKind.Null, item.GetProperty("receipt").ValueKind);   // the link is kept but can't be shown
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/inventory/summary")).StatusCode);
    }

    [Fact]
    public async Task Scan_without_AI_says_so()
    {
        var c = await _app.SignedInAsync();
        var rid = (await (await c.PostAsJsonAsync("/api/inventory/rooms", new { name = "Kitchen" })).ReadJsonAsync()).GetProperty("id").GetInt32();
        var status = await (await c.GetAsync("/api/ai/status")).ReadJsonAsync();
        Assert.False(status.GetProperty("available").GetBoolean());
        Assert.Contains("AI isn't set up", status.GetProperty("message").GetString());
        var res = await c.PostAsJsonAsync($"/api/inventory/rooms/{rid}/scan", new { imageData = Json.Png, currency = "NZD" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains("AI isn't set up", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }
}
