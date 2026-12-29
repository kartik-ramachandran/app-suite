using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using HomeInventory.Api.Data;
using HomeInventory.Api.Services;

using HomeInventory.Api.Features;

namespace HomeInventory.Api.Controllers;

/// <summary>
/// Home Inventory: rooms and items for insurance, with totals by currency, links
/// to saved receipts and warranties, a CSV export and a printable report. A room
/// photo only suggests items; the user picks and edits them before saving.
/// </summary>
[Authorize]
[ApiController]
[Route("api/inventory")]
public sealed class InventoryController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly InventoryStore _store;
    private readonly AzureVisionService _vision;
    private readonly MoneyManagerSource _money;
    private readonly PdfRenderer _pdf;
    private readonly ILogger<InventoryController> _logger;
    private const int MaxItems = 2000;
    private const int PhotoRequestLimit = 4_500_000;

    public InventoryController(AppDbContext db, InventoryStore store, AzureVisionService vision, MoneyManagerSource money, PdfRenderer pdf, ILogger<InventoryController> logger)
    { _db = db; _store = store; _vision = vision; _money = money; _pdf = pdf; _logger = logger; }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private string? UserEmail => User.FindFirstValue(ClaimTypes.Email) ?? User.FindFirstValue("email");

    // Money Manager's receipts and warranties, read once per request (read-only, from its own database).
    private MoneyData? _moneyData;
    private MoneyData Money => _moneyData ??= _money.Read(UserEmail);
    private object MoneyStatus => new { available = Money.Available, note = Money.Note };
    private static DateTime Today => DateTime.UtcNow.Date;
    private static string Now => DateTime.UtcNow.ToString("o");

    // ── Rooms ───────────────────────────────────────────────────────────────

    [HttpGet("rooms")]
    public async Task<IActionResult> Rooms()
    {
        var rooms = await _store.RoomsAsync(UserId);
        var items = await _store.ItemsAsync(UserId);
        return Ok(rooms.Select(r => RoomView(r, items)));
    }

    [HttpPost("rooms")]
    public async Task<IActionResult> CreateRoom([FromBody] RoomRequest req)
    {
        if (HomeInput.Text(req.Name, 80) is not { } name) return BadRequest(new { message = "Name the room." });
        if ((await _store.RoomsAsync(UserId)).Count >= 100) return BadRequest(new { message = "That's the most rooms one account can hold." });
        var id = (await _db.Database.SqlQuery<IdRow>($@"
            INSERT INTO ""InventoryRooms"" (""UserId"", ""Name"", ""Notes"", ""CreatedAt"") VALUES ({UserId}, {name}, {HomeInput.Text(req.Notes, 1000)}, {Now})
            RETURNING ""Id""").ToListAsync()).First().Id;
        return Ok(RoomView((await _store.RoomsAsync(UserId)).First(r => r.Id == id), []));
    }

    [HttpPut("rooms/{id:int}")]
    public async Task<IActionResult> UpdateRoom(int id, [FromBody] RoomRequest req)
    {
        if (HomeInput.Text(req.Name, 80) is not { } name) return BadRequest(new { message = "Name the room." });
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""InventoryRooms"" SET ""Name""={name}, ""Notes""={HomeInput.Text(req.Notes, 1000)} WHERE ""Id""={id} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Room not found." });
        return Ok(RoomView((await _store.RoomsAsync(UserId)).First(r => r.Id == id), await _store.ItemsAsync(UserId)));
    }

    /// <summary>Delete a room; its items stay, unassigned.</summary>
    [HttpDelete("rooms/{id:int}")]
    public async Task<IActionResult> DeleteRoom(int id)
    {
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""InventoryRooms"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Room not found." });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""InventoryItems"" SET ""RoomId""=NULL WHERE ""RoomId""={id} AND ""UserId""={UserId}");
        return Ok(new { message = "Room removed. Its items are now unassigned." });
    }

    /// <summary>The photo of one of the signed-in user's rooms.</summary>
    [HttpGet("rooms/{id:int}/image")]
    public async Task<IActionResult> RoomImage(int id)
    {
        var row = (await _db.Database.SqlQuery<InventoryStore.ImageRow>($@"SELECT ""Id"", ""ImageData"" FROM ""InventoryRooms"" WHERE ""Id""={id} AND ""UserId""={UserId}").ToListAsync()).FirstOrDefault();
        return StoredImages.Serve(this, "room", id, row?.ImageData);
    }

    /// <summary>List the items visible in a room photo with value ranges. Saves nothing.</summary>
    [RequestSizeLimit(PhotoRequestLimit)]
    [HttpPost("rooms/{id:int}/scan")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> ScanRoom(int id, [FromBody] RoomScanRequest req)
    {
        if (!(await _store.RoomsAsync(UserId)).Any(r => r.Id == id)) return NotFound(new { message = "Room not found." });
        var currency = HomeInput.Currency(req.Currency) ?? "USD";
        return await HomeVision.RunAsync(this, _vision, _logger, req.ImageData, InventoryScan.Prompt(currency),
            "List the items in this room.", raw => InventoryScan.Parse(raw, currency), 2500);
    }

    // ── Items ───────────────────────────────────────────────────────────────

    [HttpGet("items")]
    public async Task<IActionResult> Items([FromQuery] int? roomId)
    {
        var items = await _store.ItemsAsync(UserId);
        if (roomId is { } r) items = items.Where(i => i.RoomId == (r == 0 ? (int?)null : r)).ToList();
        var receipts = Money.Receipts.ToDictionary(x => x.Id);
        var warranties = Money.Warranties.ToDictionary(x => x.Id);
        return Ok(items.Select(i => ItemView(i, receipts, warranties)));
    }

    [HttpGet("items/{id:int}")]
    public async Task<IActionResult> Item(int id)
    {
        var item = (await _store.ItemsAsync(UserId)).FirstOrDefault(i => i.Id == id);
        if (item == null) return NotFound(new { message = "Item not found." });
        var receipts = Money.Receipts.ToDictionary(x => x.Id);
        var warranties = Money.Warranties.ToDictionary(x => x.Id);
        return Ok(ItemView(item, receipts, warranties));
    }

    [RequestSizeLimit(PhotoRequestLimit)]
    [HttpPost("items")]
    public async Task<IActionResult> CreateItem([FromBody] ItemRequest req)
    {
        if (await Validate(req) is { } bad) return BadRequest(new { message = bad });
        if ((await _store.ItemsAsync(UserId)).Count >= MaxItems) return BadRequest(new { message = "That's the most items one inventory can hold." });
        var id = await Insert(req);
        return await Item(id);
    }

    /// <summary>Save the items the user ticked after photographing a room, and keep that photo on the room.</summary>
    [RequestSizeLimit(PhotoRequestLimit)]
    [HttpPost("items/bulk")]
    public async Task<IActionResult> CreateItems([FromBody] BulkItemsRequest req)
    {
        if (req.Items is not { Count: > 0 } list) return BadRequest(new { message = "Tick at least one item to add." });
        if (list.Count > 60) return BadRequest(new { message = "Add at most 60 items at a time." });
        if (req.RoomId is { } room && !(await _store.RoomsAsync(UserId)).Any(r => r.Id == room)) return NotFound(new { message = "Room not found." });
        if ((await _store.ItemsAsync(UserId)).Count + list.Count > MaxItems) return BadRequest(new { message = "That's the most items one inventory can hold." });
        foreach (var item in list)
        {
            item.RoomId = req.RoomId;
            item.ImageData = null; // each item shares the room photo, kept once on the room
            if (await Validate(item) is { } bad) return BadRequest(new { message = $"{item.Name ?? "An item"}: {bad}" });
        }
        var ids = new List<int>();
        foreach (var item in list) ids.Add(await Insert(item));
        if (req.RoomId is { } rid && HomeInput.IsDataImage(req.RoomImage) && req.RoomImage!.Length <= HomeInput.MaxImageChars)
            await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""InventoryRooms"" SET ""ImageData""={req.RoomImage} WHERE ""Id""={rid} AND ""UserId""={UserId}");
        return Ok(new { added = ids.Count, ids });
    }

    [RequestSizeLimit(PhotoRequestLimit)]
    [HttpPut("items/{id:int}")]
    public async Task<IActionResult> UpdateItem(int id, [FromBody] ItemRequest req)
    {
        if (await Validate(req) is { } bad) return BadRequest(new { message = bad });
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""InventoryItems"" SET ""RoomId""={req.RoomId}, ""Name""={HomeInput.Text(req.Name, 120)}, ""Category""={HomeInput.Text(req.Category, 40)},
                ""Brand""={HomeInput.Text(req.Brand, 60)}, ""Model""={HomeInput.Text(req.Model, 80)}, ""SerialNumber""={HomeInput.Text(req.SerialNumber, 80)},
                ""Quantity""={HomeInput.Whole(req.Quantity, 1, 999) ?? 1}, ""PurchaseDate""={HomeInput.Date(req.PurchaseDate)}, ""PurchasePrice""={HomeInput.Money(req.PurchasePrice)},
                ""PurchaseCurrency""={HomeInput.Currency(req.PurchaseCurrency)}, ""EstimatedValue""={HomeInput.Money(req.EstimatedValue)},
                ""EstimatedCurrency""={HomeInput.Currency(req.EstimatedCurrency)}, ""ValueIsEstimate""={(req.ValueIsEstimate && req.EstimatedValue != null ? 1 : 0)},
                ""Notes""={HomeInput.Text(req.Notes, 2000)}, ""UpdatedAt""={Now}
            WHERE ""Id""={id} AND ""UserId""={UserId}");
        if (changed == 0) return NotFound(new { message = "Item not found." });
        if (HomeInput.IsDataImage(req.ImageData))
            await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""InventoryItems"" SET ""ImageData""={req.ImageData} WHERE ""Id""={id} AND ""UserId""={UserId}");
        else if (req.RemoveImage)
            await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE ""InventoryItems"" SET ""ImageData""=NULL WHERE ""Id""={id} AND ""UserId""={UserId}");
        return await Item(id);
    }

    [HttpDelete("items/{id:int}")]
    public async Task<IActionResult> DeleteItem(int id)
    {
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""InventoryItems"" WHERE ""Id""={id} AND ""UserId""={UserId}");
        return changed == 0 ? NotFound(new { message = "Item not found." }) : Ok(new { message = "Item removed." });
    }

    /// <summary>The photo of one of the signed-in user's items.</summary>
    [HttpGet("items/{id:int}/image")]
    public async Task<IActionResult> ItemImage(int id)
    {
        var row = (await _db.Database.SqlQuery<InventoryStore.ImageRow>($@"SELECT ""Id"", ""ImageData"" FROM ""InventoryItems"" WHERE ""Id""={id} AND ""UserId""={UserId}").ToListAsync()).FirstOrDefault();
        return StoredImages.Serve(this, "item", id, row?.ImageData);
    }

    // ── Links to receipts and warranties ────────────────────────────────────

    /// <summary>Saved receipts and warranties that look like this item, for the user to confirm.</summary>
    [HttpGet("items/{id:int}/link-suggestions")]
    public async Task<IActionResult> LinkSuggestions(int id)
    {
        var item = (await _store.ItemsAsync(UserId)).FirstOrDefault(i => i.Id == id);
        if (item == null) return NotFound(new { message = "Item not found." });
        return Ok(new
        {
            moneyManager = MoneyStatus,
            receipts = InventoryMath.MatchReceipts(item, Money.Receipts),
            warranties = InventoryMath.MatchWarranties(item, Money.Warranties),
        });
    }

    /// <summary>Set (or clear, with null) the item's linked receipt and warranty.</summary>
    [HttpPut("items/{id:int}/links")]
    public async Task<IActionResult> SetLinks(int id, [FromBody] LinksRequest req)
    {
        if (!(await _store.ItemsAsync(UserId)).Any(i => i.Id == id)) return NotFound(new { message = "Item not found." });
        if (req.ReceiptId is { } rid && !Money.Receipts.Any(r => r.Id == rid)) return NotFound(new { message = "Receipt not found." });
        if (req.WarrantyId is { } wid && !Money.Warranties.Any(w => w.Id == wid)) return NotFound(new { message = "Warranty not found." });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""InventoryItems"" SET ""ReceiptId""={req.ReceiptId}, ""WarrantyId""={req.WarrantyId}, ""UpdatedAt""={Now} WHERE ""Id""={id} AND ""UserId""={UserId}");
        return await Item(id);
    }

    // ── Totals and exports ──────────────────────────────────────────────────

    [HttpGet("summary")]
    public async Task<IActionResult> Summary()
    {
        var rooms = await _store.RoomsAsync(UserId);
        var items = await _store.ItemsAsync(UserId);
        return Ok(new
        {
            itemCount = items.Count,
            totals = InventoryMath.Totals(items),
            estimatedCount = items.Count(i => i.ValueIsEstimate == 1 && i.EstimatedValue != null),
            unvaluedCount = items.Count(i => InventoryMath.Value(i) == null),
            moneyManager = MoneyStatus,
            pdfAvailable = _pdf.IsAvailable,
            unassigned = new { count = items.Count(i => i.RoomId == null || rooms.All(r => r.Id != i.RoomId)), totals = InventoryMath.Totals(items.Where(i => i.RoomId == null || rooms.All(r => r.Id != i.RoomId))) },
        });
    }

    [HttpGet("export/csv")]
    public async Task<IActionResult> ExportCsv()
    {
        var rooms = (await _store.RoomsAsync(UserId)).ToDictionary(r => r.Id, r => r.Name ?? "Room");
        var receipts = Money.Receipts.ToDictionary(r => r.Id);
        var csv = InventoryReport.Csv(await _store.ItemsAsync(UserId), rooms, receipts);
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv", $"home-inventory-{HomeInput.Format(Today)}.csv");
    }

    /// <summary>The insurance report as PDF (default) or HTML. <paramref name="preparedBy"/> is the name printed on it.</summary>
    [HttpGet("export/report")]
    public async Task<IActionResult> ExportReport([FromQuery] string? format, [FromQuery] string? preparedBy)
    {
        var rooms = await _store.RoomsAsync(UserId);
        var items = await _store.ItemsAsync(UserId);
        var receipts = Money.Receipts.ToDictionary(r => r.Id);
        var warranties = Money.Warranties.ToDictionary(w => w.Id);
        var images = (await _store.ItemImagesAsync(UserId)).Where(i => i.ImageData != null).ToDictionary(i => i.Id, i => i.ImageData!);
        // Items without their own photo show the photo of the room they were added from.
        var roomImages = (await _db.Database.SqlQuery<InventoryStore.ImageRow>($@"
            SELECT ""Id"", ""ImageData"" FROM ""InventoryRooms"" WHERE ""UserId""={UserId} AND ""ImageData"" IS NOT NULL AND ""ImageData"" <> ''").ToListAsync())
            .ToDictionary(r => r.Id, r => r.ImageData!);
        foreach (var i in items.Where(i => !images.ContainsKey(i.Id) && i.RoomId is { } r && roomImages.ContainsKey(r)))
            images[i.Id] = roomImages[i.RoomId!.Value];

        var html = InventoryReport.Html(HomeInput.Text(preparedBy, 120), Today, rooms, items, receipts, warranties, images);
        var fileBase = $"home-inventory-{HomeInput.Format(Today)}";
        if (string.Equals(format, "html", StringComparison.OrdinalIgnoreCase))
            return File(Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8", fileBase + ".html");
        const string noPdf = "PDF export needs Chrome, Chromium or Edge on this computer. Download the printable report and print it to PDF instead.";
        if (!_pdf.IsAvailable) return StatusCode(503, new { message = noPdf });
        try
        {
            var pdf = await _pdf.RenderAsync(html, HttpContext.RequestAborted);
            return File(pdf, "application/pdf", fileBase + ".pdf");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            _logger.LogWarning(ex, "Inventory PDF export failed");
            return StatusCode(503, new { message = noPdf });
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private async Task<int> Insert(ItemRequest req)
    {
        var now = Now;
        var image = HomeInput.IsDataImage(req.ImageData) ? req.ImageData : null;
        return (await _db.Database.SqlQuery<IdRow>($@"
            INSERT INTO ""InventoryItems"" (""UserId"", ""RoomId"", ""Name"", ""Category"", ""Brand"", ""Model"", ""SerialNumber"", ""Quantity"", ""PurchaseDate"",
                ""PurchasePrice"", ""PurchaseCurrency"", ""EstimatedValue"", ""EstimatedCurrency"", ""ValueIsEstimate"", ""Notes"", ""ImageData"", ""CreatedAt"", ""UpdatedAt"")
            VALUES ({UserId}, {req.RoomId}, {HomeInput.Text(req.Name, 120)}, {HomeInput.Text(req.Category, 40)}, {HomeInput.Text(req.Brand, 60)}, {HomeInput.Text(req.Model, 80)},
                {HomeInput.Text(req.SerialNumber, 80)}, {HomeInput.Whole(req.Quantity, 1, 999) ?? 1}, {HomeInput.Date(req.PurchaseDate)}, {HomeInput.Money(req.PurchasePrice)},
                {HomeInput.Currency(req.PurchaseCurrency)}, {HomeInput.Money(req.EstimatedValue)}, {HomeInput.Currency(req.EstimatedCurrency)},
                {(req.ValueIsEstimate && req.EstimatedValue != null ? 1 : 0)}, {HomeInput.Text(req.Notes, 2000)}, {image}, {now}, {now})
            RETURNING ""Id""").ToListAsync()).First().Id;
    }

    private async Task<string?> Validate(ItemRequest r)
    {
        if (HomeInput.Text(r.Name, 120) == null) return "Name the item.";
        if (r.Quantity != null && HomeInput.Whole(r.Quantity, 1, 999) == null) return "Quantity must be between 1 and 999.";
        if (HomeInput.IsBadDate(r.PurchaseDate)) return "Use a valid purchase date.";
        if (r.PurchasePrice != null && HomeInput.Money(r.PurchasePrice) == null) return "Enter a valid purchase price.";
        if (r.EstimatedValue != null && HomeInput.Money(r.EstimatedValue) == null) return "Enter a valid estimated value.";
        if (r.ImageData is { Length: > HomeInput.MaxImageChars }) return "That photo is too large.";
        if (r.ImageData is { Length: > 0 } && !HomeInput.IsDataImage(r.ImageData)) return "That photo couldn't be read.";
        if (r.RoomId is { } room && !(await _store.RoomsAsync(UserId)).Any(x => x.Id == room)) return "That room doesn't exist.";
        return null;
    }

    private static object RoomView(InventoryRoomRow r, List<InventoryItemRow> items)
    {
        var own = items.Where(i => i.RoomId == r.Id).ToList();
        return new
        {
            r.Id, r.Name, r.Notes, itemCount = own.Count, totals = InventoryMath.Totals(own),
            imageUrl = StoredImages.Url($"/inventory/rooms/{r.Id}/image", r.ImageLength),
        };
    }

    private static object ItemView(InventoryItemRow i, Dictionary<int, ReceiptRef> receipts, Dictionary<int, WarrantyRef> warranties)
    {
        var value = InventoryMath.Value(i);
        var receipt = i.ReceiptId is { } rid && receipts.TryGetValue(rid, out var r) ? r : null;
        var warranty = i.WarrantyId is { } wid && warranties.TryGetValue(wid, out var w) ? w : null;
        return new
        {
            i.Id, i.RoomId, i.Name, i.Category, i.Brand, i.Model, i.SerialNumber, quantity = i.Quantity ?? 1, i.PurchaseDate, i.PurchasePrice, i.PurchaseCurrency,
            i.EstimatedValue, i.EstimatedCurrency, valueIsEstimate = i.ValueIsEstimate == 1, i.Notes,
            value = value is { } v ? new { amount = v.Amount, currency = v.Currency, estimate = v.Estimate } : null,
            imageUrl = StoredImages.Url($"/inventory/items/{i.Id}/image", i.ImageLength),
            receipt = receipt == null ? null : new { receipt.Id, receipt.Merchant, receipt.PurchaseDate, receipt.Total, receipt.Currency },
            warranty = warranty == null ? null : new { warranty.Id, warranty.Product, warranty.Brand, warranty.ExpiryDate, status = InventoryMath.WarrantyStatus(warranty.ExpiryDate, Today) },
        };
    }

    public sealed class IdRow { public int Id { get; set; } }
}

public sealed class RoomRequest
{
    public string? Name { get; set; }
    public string? Notes { get; set; }
}

public sealed class RoomScanRequest
{
    public string? ImageData { get; set; }
    /// <summary>The currency to estimate values in.</summary>
    public string? Currency { get; set; }
}

public sealed class ItemRequest
{
    public int? RoomId { get; set; }
    public string? Name { get; set; }
    public string? Category { get; set; }
    public string? Brand { get; set; }
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public int? Quantity { get; set; }
    public string? PurchaseDate { get; set; }
    public double? PurchasePrice { get; set; }
    public string? PurchaseCurrency { get; set; }
    public double? EstimatedValue { get; set; }
    public string? EstimatedCurrency { get; set; }
    /// <summary>True when the estimated value came from the AI, so it's always labelled as an estimate.</summary>
    public bool ValueIsEstimate { get; set; }
    public string? Notes { get; set; }
    public string? ImageData { get; set; }
    public bool RemoveImage { get; set; }
}

public sealed class BulkItemsRequest
{
    public int? RoomId { get; set; }
    public List<ItemRequest>? Items { get; set; }
    /// <summary>The room photo the items came from, kept on the room.</summary>
    public string? RoomImage { get; set; }
}

public sealed class LinksRequest
{
    public int? ReceiptId { get; set; }
    public int? WarrantyId { get; set; }
}
