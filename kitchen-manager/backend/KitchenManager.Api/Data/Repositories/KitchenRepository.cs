using Microsoft.EntityFrameworkCore;
using KitchenManager.Api.Services;

namespace KitchenManager.Api.Data.Repositories;

public sealed class PantryRow
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public string? Category { get; set; }
    public double? CaloriesPer100g { get; set; }
    public string? Macros { get; set; }
    public string? ServingNote { get; set; }
    public string? Quantity { get; set; }
    public string? CreatedAt { get; set; }
}

public class MealRow
{
    public int Id { get; set; }
    public string? LoggedDate { get; set; }
    public string? Title { get; set; }
    public double? Calories { get; set; }
    public double? Protein { get; set; }
    public double? Carbs { get; set; }
    public double? Fat { get; set; }
    public string? ItemsJson { get; set; }
    public string? HealthNote { get; set; }
    public string? ImageData { get; set; }
    public string? CreatedAt { get; set; }
}

/// <summary>A diary entry in a list: <c>imageUrl</c> is a signed link to the photo, and ImageData is null unless asked for.</summary>
public sealed class MealListRow : MealRow
{
    [System.Text.Json.Serialization.JsonIgnore] public int HasImage { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped] public string? ImageUrl { get; set; }
}

public sealed class KitchenPrefsRow
{
    public string? Cuisines { get; set; }
    public string? SpiceLevel { get; set; }
    public string? DietGoal { get; set; }
    public string? Allergies { get; set; }
}

public sealed class ShoppingRow
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public int Checked { get; set; }
    public string? CreatedAt { get; set; }
}

/// <summary>
/// The kitchen tables (PantryItems, KitchenPrefs, ShoppingList, MealLog). They
/// have no EF entity (see SchemaStatements), so this is where their SQL lives.
/// Every statement is scoped by user id except <see cref="GetMealImageAsync"/>.
/// </summary>
public sealed class KitchenRepository
{
    private readonly PromptDbContext _db;
    public KitchenRepository(PromptDbContext db) => _db = db;

    private static string Now => DateTime.UtcNow.ToString("o");

    // ── Preferences ─────────────────────────────────────────────────────────

    public async Task<KitchenPrefsRow?> GetPrefsAsync(string userId, CancellationToken ct = default) =>
        (await _db.Database.SqlQuery<KitchenPrefsRow>(
            $@"SELECT ""Cuisines"", ""SpiceLevel"", ""DietGoal"", ""Allergies"" FROM ""KitchenPrefs"" WHERE ""UserId""={userId}").ToListAsync(ct)).FirstOrDefault();

    public Task SavePrefsAsync(string userId, string? cuisines, string? spiceLevel, string? dietGoal, string? allergies, CancellationToken ct = default) =>
        _db.Database.ExecuteSqlAsync($@"
            INSERT INTO ""KitchenPrefs"" (""UserId"", ""Cuisines"", ""SpiceLevel"", ""DietGoal"", ""Allergies"", ""UpdatedAt"")
            VALUES ({userId}, {cuisines ?? ""}, {spiceLevel ?? ""}, {dietGoal ?? ""}, {allergies ?? ""}, {Now})
            ON CONFLICT (""UserId"") DO UPDATE SET
                ""Cuisines""=excluded.""Cuisines"",
                ""SpiceLevel""=excluded.""SpiceLevel"",
                ""DietGoal""=excluded.""DietGoal"",
                ""Allergies""=excluded.""Allergies"",
                ""UpdatedAt""=excluded.""UpdatedAt""", ct);

    /// <summary>Dietary preferences saved in Travel, used when no kitchen allergies are set.</summary>
    public async Task<string?> GetTravelDietAsync(string userId, CancellationToken ct = default) =>
        (await _db.Database.SqlQuery<string?>(
            $@"SELECT ""DietaryPreferences"" AS ""Value"" FROM ""UserTravelPrefs"" WHERE ""UserId""={userId}").ToListAsync(ct)).FirstOrDefault();

    // ── Pantry ──────────────────────────────────────────────────────────────

    public Task<List<PantryRow>> GetPantryAsync(string userId, int skip, int take, CancellationToken ct = default)
    {
        (skip, take) = Paging.Clamp(skip, take);
        return _db.Database.SqlQuery<PantryRow>($@"
            SELECT ""Id"", ""Name"", ""Category"", ""CaloriesPer100g"", ""Macros"", ""ServingNote"", ""Quantity"", ""CreatedAt"" FROM ""PantryItems""
            WHERE ""UserId""={userId} ORDER BY ""Category"", ""Name"", ""Id"" LIMIT {take} OFFSET {skip}").ToListAsync(ct);
    }

    /// <summary>The whole pantry, for matching recipes.</summary>
    public Task<List<PantryRow>> GetAllPantryAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<PantryRow>($@"
            SELECT ""Id"", ""Name"", ""Category"", ""CaloriesPer100g"", ""Macros"", ""ServingNote"", ""Quantity"", ""CreatedAt"" FROM ""PantryItems""
            WHERE ""UserId""={userId} ORDER BY ""Category"", ""Name""").ToListAsync(ct);

    /// <summary>Lower-cased names already in the pantry.</summary>
    public async Task<HashSet<string>> GetPantryNamesAsync(string userId, CancellationToken ct = default) =>
        (await _db.Database.SqlQuery<string?>(
            $@"SELECT ""Name"" AS ""Value"" FROM ""PantryItems"" WHERE ""UserId""={userId}").ToListAsync(ct))
        .Where(n => n != null).Select(n => n!.ToLowerInvariant()).ToHashSet();

    public async Task<PantryRow?> AddPantryItemAsync(string userId, string name, string? category, string? quantity = null,
        double? caloriesPer100g = null, string? macros = null, string? servingNote = null, CancellationToken ct = default) =>
        (await _db.Database.SqlQuery<PantryRow>($@"
            INSERT INTO ""PantryItems"" (""UserId"", ""Name"", ""Category"", ""CaloriesPer100g"", ""Macros"", ""ServingNote"", ""Quantity"", ""CreatedAt"")
            VALUES ({userId}, {name}, {category}, {caloriesPer100g}, {macros}, {servingNote}, {quantity}, {Now})
            RETURNING ""Id"", ""Name"", ""Category"", ""CaloriesPer100g"", ""Macros"", ""ServingNote"", ""Quantity"", ""CreatedAt""").ToListAsync(ct)).FirstOrDefault();

    public Task DeletePantryItemAsync(string userId, int id, CancellationToken ct = default) =>
        _db.Database.ExecuteSqlAsync($@"DELETE FROM ""PantryItems"" WHERE ""Id""={id} AND ""UserId""={userId}", ct);

    public Task ClearPantryAsync(string userId, CancellationToken ct = default) =>
        _db.Database.ExecuteSqlAsync($@"DELETE FROM ""PantryItems"" WHERE ""UserId""={userId}", ct);

    // ── Shopping list ───────────────────────────────────────────────────────

    public Task<List<ShoppingRow>> GetShoppingAsync(string userId, int skip = 0, int take = Paging.DefaultTake, CancellationToken ct = default)
    {
        (skip, take) = Paging.Clamp(skip, take);
        return _db.Database.SqlQuery<ShoppingRow>($@"
            SELECT ""Id"", ""Name"", ""Checked"", ""CreatedAt"" FROM ""ShoppingList""
            WHERE ""UserId""={userId} ORDER BY ""Checked"", ""Id"" LIMIT {take} OFFSET {skip}").ToListAsync(ct);
    }

    /// <summary>Add the names that are not already on the list (case-insensitive).</summary>
    public async Task AddShoppingAsync(string userId, IEnumerable<string> names, CancellationToken ct = default)
    {
        var existing = (await _db.Database.SqlQuery<string?>(
                $@"SELECT ""Name"" AS ""Value"" FROM ""ShoppingList"" WHERE ""UserId""={userId}").ToListAsync(ct))
            .Where(n => n != null).Select(n => n!.ToLowerInvariant()).ToHashSet();
        foreach (var name in names)
        {
            if (!existing.Add(name.ToLowerInvariant())) continue;
            await _db.Database.ExecuteSqlAsync($@"
                INSERT INTO ""ShoppingList"" (""UserId"", ""Name"", ""Checked"", ""CreatedAt"") VALUES ({userId}, {name}, {0}, {Now})", ct);
        }
    }

    public Task SetShoppingCheckedAsync(string userId, int id, bool isChecked, CancellationToken ct = default) =>
        _db.Database.ExecuteSqlAsync(
            $@"UPDATE ""ShoppingList"" SET ""Checked""={(isChecked ? 1 : 0)} WHERE ""Id""={id} AND ""UserId""={userId}", ct);

    public Task DeleteShoppingAsync(string userId, int id, CancellationToken ct = default) =>
        _db.Database.ExecuteSqlAsync($@"DELETE FROM ""ShoppingList"" WHERE ""Id""={id} AND ""UserId""={userId}", ct);

    /// <summary>Remove ticked-off items, or everything.</summary>
    public Task ClearShoppingAsync(string userId, bool all, CancellationToken ct = default) =>
        all
            ? _db.Database.ExecuteSqlAsync($@"DELETE FROM ""ShoppingList"" WHERE ""UserId""={userId}", ct)
            : _db.Database.ExecuteSqlAsync($@"DELETE FROM ""ShoppingList"" WHERE ""UserId""={userId} AND ""Checked""={1}", ct);

    // ── Meal log ────────────────────────────────────────────────────────────

    public async Task<int> LogMealAsync(string userId, string date, PlateEstimate m, string? imageData, CancellationToken ct = default) =>
        (await _db.Database.SqlQuery<int>($@"
            INSERT INTO ""MealLog"" (""UserId"", ""LoggedDate"", ""Title"", ""Calories"", ""Protein"", ""Carbs"", ""Fat"", ""ItemsJson"", ""HealthNote"", ""ImageData"", ""CreatedAt"")
            VALUES ({userId}, {date}, {m.Title}, {m.Calories}, {m.Protein}, {m.Carbs}, {m.Fat}, {m.DishesJson}, {m.HealthNote}, {imageData}, {Now})
            RETURNING ""Id"" AS ""Value""").ToListAsync(ct)).FirstOrDefault();

    public Task<List<MealListRow>> GetMealsAsync(string userId, string date, bool includeImages, int skip, int take, CancellationToken ct = default)
    {
        (skip, take) = Paging.Clamp(skip, take);
        var withImages = includeImages ? 1 : 0;
        return _db.Database.SqlQuery<MealListRow>($@"
            SELECT ""Id"", ""LoggedDate"", ""Title"", ""Calories"", ""Protein"", ""Carbs"", ""Fat"", ""ItemsJson"", ""HealthNote"",
                   CASE WHEN {withImages} = 1 THEN ""ImageData"" ELSE NULL END AS ""ImageData"", ""CreatedAt"",
                   CASE WHEN ""ImageData"" IS NULL OR ""ImageData"" = '' THEN 0 ELSE 1 END AS ""HasImage""
            FROM ""MealLog"" WHERE ""UserId""={userId} AND ""LoggedDate""={date} ORDER BY ""Id"" DESC LIMIT {take} OFFSET {skip}").ToListAsync(ct);
    }

    /// <summary>A photo and its owner, NOT scoped to a user: the caller must authorise.</summary>
    public async Task<StoredImageRow?> GetMealImageAsync(int id, CancellationToken ct = default) =>
        (await _db.Database.SqlQuery<StoredImageRow>($@"
            SELECT ""UserId"", ""ImageData"" FROM ""MealLog"" WHERE ""Id""={id}").ToListAsync(ct)).FirstOrDefault();

    public Task DeleteMealAsync(string userId, int id, CancellationToken ct = default) =>
        _db.Database.ExecuteSqlAsync($@"DELETE FROM ""MealLog"" WHERE ""Id""={id} AND ""UserId""={userId}", ct);
}
