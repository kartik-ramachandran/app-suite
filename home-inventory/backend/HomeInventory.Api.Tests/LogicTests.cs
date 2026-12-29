using HomeInventory.Api.Features;
using HomeInventory.Api.Services;

namespace HomeInventory.Api.Tests;

public class InventoryMathTests
{
    [Fact]
    public void Value_prefers_the_estimate_times_quantity()
    {
        Assert.Equal((300.0, "NZD", true), InventoryMath.Value(new InventoryItemRow { Quantity = 2, EstimatedValue = 150, EstimatedCurrency = "NZD", PurchasePrice = 99, PurchaseCurrency = "NZD", ValueIsEstimate = 1 }));
        Assert.Equal((99.0, "AUD", false), InventoryMath.Value(new InventoryItemRow { PurchasePrice = 99, PurchaseCurrency = "AUD" }));
        Assert.Null(InventoryMath.Value(new InventoryItemRow { Name = "Mystery" }));
    }

    [Fact]
    public void Totals_never_add_currencies_together()
    {
        var totals = InventoryMath.Totals([
            new InventoryItemRow { PurchasePrice = 100, PurchaseCurrency = "NZD" },
            new InventoryItemRow { PurchasePrice = 50.25, PurchaseCurrency = "nzd" },
            new InventoryItemRow { PurchasePrice = 500, PurchaseCurrency = "USD" },
            new InventoryItemRow { Name = "No value" },
        ]);
        Assert.Equal([new CurrencyTotal("USD", 500), new CurrencyTotal("NZD", 150.25)], totals);
    }

    [Fact]
    public void Receipts_match_on_words_date_and_price()
    {
        var item = new InventoryItemRow { Name = "Espresso machine", Brand = "Breville", PurchaseDate = "2026-03-02", PurchasePrice = 649 };
        var receipts = new[]
        {
            new ReceiptRef { Id = 1, Merchant = "Harvey Norman", PurchaseDate = "2026-03-01", Total = 649, Currency = "NZD", ItemsJson = """[{"name":"Breville Barista espresso","price":649}]""" },
            new ReceiptRef { Id = 2, Merchant = "Countdown", PurchaseDate = "2026-03-01", Total = 82.1, ItemsJson = """[{"name":"Milk","price":3}]""" },
            new ReceiptRef { Id = 3, Merchant = "Breville store", PurchaseDate = "2024-01-01", Total = 20, ItemsJson = "not json" },
        };
        var matches = InventoryMath.MatchReceipts(item, receipts);
        Assert.Equal([1, 3], matches.Select(m => m.Id));
        Assert.Contains("same price", matches[0].Reason);
    }

    [Fact]
    public void Warranties_need_a_shared_word()
    {
        var item = new InventoryItemRow { Name = "Television", Brand = "Sony", PurchaseDate = "2025-11-20" };
        var matches = InventoryMath.MatchWarranties(item, [
            new WarrantyRef { Id = 4, Product = "Bravia television", Brand = "Sony", PurchaseDate = "2025-11-21", ExpiryDate = "2027-11-21" },
            new WarrantyRef { Id = 5, Product = "Fridge", Brand = "LG" },
        ]);
        var m = Assert.Single(matches);
        Assert.Equal(4, m.Id);
        Assert.Equal("active", InventoryMath.WarrantyStatus(m.Date, new DateTime(2026, 12, 29)));
        Assert.Equal("expired", InventoryMath.WarrantyStatus("2026-01-01", new DateTime(2026, 12, 29)));
    }
}

public class ReportTests
{
    [Fact]
    public void Csv_cells_are_quoted_and_never_formulas()
    {
        Assert.Equal("'=SUM(A1)", InventoryReport.Cell("=SUM(A1)"));
        Assert.Equal("\"Sofa, 3 seat\"", InventoryReport.Cell("Sofa, 3 seat"));
        Assert.Equal("\"He said \"\"hi\"\"\"", InventoryReport.Cell("He said \"hi\""));
    }

    [Fact]
    public void Report_escapes_everything_the_user_typed()
    {
        var rooms = new[] { new InventoryRoomRow { Id = 1, Name = "<b>Lounge</b>" } };
        var items = new[] { new InventoryItemRow { Id = 9, RoomId = 1, Name = "<script>alert(1)</script>", PurchasePrice = 10, PurchaseCurrency = "NZD", Notes = "\"><img src=x onerror=alert(1)>" } };
        var images = new Dictionary<int, string> { [9] = "javascript:alert(1)" };
        var html = InventoryReport.Html("Sam & Co", new DateTime(2026, 12, 29), rooms, items, new Dictionary<int, ReceiptRef>(), new Dictionary<int, WarrantyRef>(), images);
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<img src=x", html);
        Assert.DoesNotContain("javascript:", html);
        Assert.Contains("&lt;b&gt;Lounge&lt;/b&gt;", html);
        Assert.Contains("Sam &amp; Co", html);
        Assert.Contains("NZD 10.00", html);
    }

    [Fact]
    public void Pdf_page_is_pinned_with_a_restrictive_csp()
    {
        var pinned = PdfRenderer.Pin("<!doctype html><html><head><title>x</title></head><body>hi</body></html>");
        Assert.Contains("Content-Security-Policy", pinned);
        Assert.Contains("default-src 'none'", pinned);
        Assert.Contains("script-src 'none'", pinned);
        Assert.StartsWith("<!doctype html><html><head><meta charset", pinned);
    }
}

public class RoomScanTests
{
    [Fact]
    public void Parses_items_dedupes_and_orders_ranges()
    {
        var scan = InventoryScan.Parse("""{"items":[{"name":"Sofa","category":"Furniture","quantity":1,"estimatedLow":1500,"estimatedHigh":800},{"name":"sofa"},{"name":"Lamp","category":"lighting","quantity":"2"}]}""", "NZD");
        Assert.Equal(["Sofa", "Lamp"], scan.Items.Select(i => i.Name));
        Assert.Equal((800.0, 1500.0), (scan.Items[0].EstimatedLow!.Value, scan.Items[0].EstimatedHigh!.Value));
        Assert.Equal("furniture", scan.Items[0].Category);
        Assert.Equal(("other", 2), (scan.Items[1].Category, scan.Items[1].Quantity));
    }

    [Fact]
    public void Not_a_room_is_a_user_facing_error()
    {
        Assert.Throws<UserFacingException>(() => InventoryScan.Parse("""{"error":"not-room"}""", "NZD"));
        Assert.Throws<UserFacingException>(() => InventoryScan.Parse("""{"items":[]}""", "NZD"));
    }
}
