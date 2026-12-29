using Microsoft.Data.Sqlite;

namespace HomeInventory.Api.Features;

/// <summary>What could be read from Money Manager for one person.</summary>
/// <param name="Available">False when Money Manager isn't set up (no database, or not the tables this needs).</param>
/// <param name="Note">Why not, in a sentence for the screen; null when available.</param>
public sealed record MoneyData(bool Available, string? Note, IReadOnlyList<ReceiptRef> Receipts, IReadOnlyList<WarrantyRef> Warranties)
{
    public static MoneyData NotSetUp(string note) => new(false, note, [], []);
}

/// <summary>
/// Receipts and warranties saved in Money Manager, the sibling Atrium app, so an
/// item can be linked to the receipt it was bought on and its warranty.
///
/// Under Atrium every app's data folder sits side by side (APP_DATA_DIR is this
/// app's own), so Money Manager's database is ../money-manager/app.db. It is
/// opened READ-ONLY and never written. Its tables (backend/MoneyManager.Api/Data/
/// SchemaStatements.cs): Receipts (Id, UserId, Merchant, PurchaseDate, Currency,
/// Total, ItemsJson, …) and Warranties (Id, UserId, Product, Brand, Retailer,
/// PurchaseDate, ExpiryDate, …); the person is matched by email in its Users
/// table (in local mode both apps' owner is owner@local.invalid). A missing
/// database, table, column or person means "Money Manager isn't set up": the
/// links section says so and everything else still works. Photos are never read.
/// </summary>
public sealed class MoneyManagerSource
{
    public const string Slug = "money-manager";
    private readonly ILogger<MoneyManagerSource> _logger;
    public MoneyManagerSource(ILogger<MoneyManagerSource> logger) => _logger = logger;

    /// <summary>Money Manager's database file, or null when this app isn't run by Atrium.</summary>
    public static string? DatabasePath() => AppData.SuiteRoot() is { } root ? Path.Combine(root, Slug, "app.db") : null;

    public MoneyData Read(string? email)
    {
        var path = DatabasePath();
        if (path is null || !File.Exists(path) || new FileInfo(path).Length == 0)
            return MoneyData.NotSetUp("Money Manager isn't set up on this computer, so there are no receipts or warranties to link.");
        if (string.IsNullOrWhiteSpace(email))
            return MoneyData.NotSetUp("Couldn't tell who you are in Money Manager.");
        try
        {
            var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = false }.ToString();
            using var conn = new SqliteConnection(cs);
            conn.Open();
            if (!HasColumns(conn, "Users", "Id", "Email"))
                return MoneyData.NotSetUp("Money Manager hasn't been opened yet, so there are no receipts or warranties to link.");
            string? owner;
            using (var c = conn.CreateCommand())
            {
                c.CommandText = "SELECT CAST(Id AS TEXT) FROM Users WHERE lower(Email) = lower($email) LIMIT 1";
                c.Parameters.AddWithValue("$email", email);
                owner = c.ExecuteScalar() as string;
            }
            if (owner is null)
                return MoneyData.NotSetUp("You have no receipts or warranties in Money Manager yet.");

            var receipts = HasColumns(conn, "Receipts", "Id", "UserId", "Merchant", "PurchaseDate", "Currency", "Total", "ItemsJson")
                ? ReadReceipts(conn, owner) : null;
            var warranties = HasColumns(conn, "Warranties", "Id", "UserId", "Product", "Brand", "Retailer", "PurchaseDate", "ExpiryDate")
                ? ReadWarranties(conn, owner) : null;
            if (receipts is null && warranties is null)
                return MoneyData.NotSetUp("Money Manager has no receipts or warranties section yet.");
            return new MoneyData(true, null, receipts ?? [], warranties ?? []);
        }
        catch (SqliteException ex)
        {
            _logger.LogWarning(ex, "Couldn't read Money Manager's database");
            return MoneyData.NotSetUp("Money Manager's data couldn't be read just now.");
        }
    }

    private static bool HasColumns(SqliteConnection conn, string table, params string[] columns)
    {
        using var c = conn.CreateCommand();
        c.CommandText = "SELECT name FROM pragma_table_info($t)";
        c.Parameters.AddWithValue("$t", table);
        var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var r = c.ExecuteReader();
        while (r.Read()) have.Add(r.GetString(0));
        return columns.All(have.Contains);
    }

    private static string? Str(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture);

    private static List<ReceiptRef> ReadReceipts(SqliteConnection conn, string owner)
    {
        var list = new List<ReceiptRef>();
        using var c = conn.CreateCommand();
        c.CommandText = @"SELECT Id, Merchant, PurchaseDate, CAST(Total AS REAL), Currency, ItemsJson FROM Receipts
                          WHERE CAST(UserId AS TEXT) = $owner ORDER BY PurchaseDate DESC, Id DESC LIMIT 2000";
        c.Parameters.AddWithValue("$owner", owner);
        using var r = c.ExecuteReader();
        while (r.Read())
            list.Add(new ReceiptRef
            {
                Id = r.GetInt32(0), Merchant = Str(r, 1), PurchaseDate = Str(r, 2),
                Total = r.IsDBNull(3) ? null : r.GetDouble(3), Currency = Str(r, 4), ItemsJson = Str(r, 5),
            });
        return list;
    }

    private static List<WarrantyRef> ReadWarranties(SqliteConnection conn, string owner)
    {
        var list = new List<WarrantyRef>();
        using var c = conn.CreateCommand();
        c.CommandText = @"SELECT Id, Product, Brand, Retailer, PurchaseDate, ExpiryDate FROM Warranties
                          WHERE CAST(UserId AS TEXT) = $owner ORDER BY ExpiryDate, Id LIMIT 2000";
        c.Parameters.AddWithValue("$owner", owner);
        using var r = c.ExecuteReader();
        while (r.Read())
            list.Add(new WarrantyRef
            {
                Id = r.GetInt32(0), Product = Str(r, 1), Brand = Str(r, 2), Retailer = Str(r, 3), PurchaseDate = Str(r, 4), ExpiryDate = Str(r, 5),
            });
        return list;
    }
}
