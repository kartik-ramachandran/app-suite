using Microsoft.EntityFrameworkCore;

namespace HomeInventory.Api.Data;

/// <summary>The feature tables: raw SQL, created if missing, never dropped.</summary>
public static class Schema
{
    private const string PK = "INTEGER PRIMARY KEY AUTOINCREMENT";

    public static IEnumerable<string> Statements()
    {
        yield return $@"CREATE TABLE IF NOT EXISTS ""InventoryRooms"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""Name"" TEXT, ""Notes"" TEXT, ""ImageData"" TEXT, ""CreatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_InventoryRooms_UserId"" ON ""InventoryRooms"" (""UserId"", ""Id"")";

        // ReceiptId / WarrantyId point at rows in Money Manager's database (read-only, never joined in SQL).
        yield return $@"CREATE TABLE IF NOT EXISTS ""InventoryItems"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""RoomId"" INTEGER, ""Name"" TEXT, ""Category"" TEXT, ""Brand"" TEXT, ""Model"" TEXT, ""SerialNumber"" TEXT, ""Quantity"" INTEGER,
            ""PurchaseDate"" TEXT, ""PurchasePrice"" REAL, ""PurchaseCurrency"" TEXT, ""EstimatedValue"" REAL, ""EstimatedCurrency"" TEXT,
            ""ValueIsEstimate"" INTEGER NOT NULL DEFAULT 0, ""Notes"" TEXT, ""ImageData"" TEXT, ""ReceiptId"" INTEGER, ""WarrantyId"" INTEGER,
            ""CreatedAt"" TEXT, ""UpdatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_InventoryItems_UserId"" ON ""InventoryItems"" (""UserId"", ""RoomId"")";
    }

    public static async Task EnsureAsync(AppDbContext db)
    {
        foreach (var sql in Statements()) await db.Database.ExecuteSqlRawAsync(sql);
    }
}
