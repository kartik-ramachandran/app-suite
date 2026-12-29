using Microsoft.EntityFrameworkCore;
using HomeInventory.Api.Data;

namespace HomeInventory.Api.Features;

/// <summary>Reads for the inventory, always scoped to one user.</summary>
public sealed class InventoryStore
{
    private readonly AppDbContext _db;
    public InventoryStore(AppDbContext db) => _db = db;

    public Task<List<InventoryRoomRow>> RoomsAsync(string userId) =>
        _db.Database.SqlQuery<InventoryRoomRow>($@"
            SELECT ""Id"", ""Name"", ""Notes"", COALESCE(LENGTH(""ImageData""), 0) AS ""ImageLength""
            FROM ""InventoryRooms"" WHERE ""UserId""={userId} ORDER BY ""Name"", ""Id""").ToListAsync();

    public Task<List<InventoryItemRow>> ItemsAsync(string userId) =>
        _db.Database.SqlQuery<InventoryItemRow>($@"
            SELECT ""Id"", ""RoomId"", ""Name"", ""Category"", ""Brand"", ""Model"", ""SerialNumber"", ""Quantity"", ""PurchaseDate"", ""PurchasePrice"",
                   ""PurchaseCurrency"", ""EstimatedValue"", ""EstimatedCurrency"", ""ValueIsEstimate"", ""Notes"", ""ReceiptId"", ""WarrantyId"",
                   COALESCE(LENGTH(""ImageData""), 0) AS ""ImageLength""
            FROM ""InventoryItems"" WHERE ""UserId""={userId} ORDER BY ""Name"", ""Id""").ToListAsync();



    public sealed class ImageRow { public int Id { get; set; } public string? ImageData { get; set; } }

    /// <summary>Photos for the given items (for the printed report).</summary>
    public Task<List<ImageRow>> ItemImagesAsync(string userId) =>
        _db.Database.SqlQuery<ImageRow>($@"
            SELECT ""Id"", ""ImageData"" FROM ""InventoryItems""
            WHERE ""UserId""={userId} AND ""ImageData"" IS NOT NULL AND ""ImageData"" <> ''").ToListAsync();
}
