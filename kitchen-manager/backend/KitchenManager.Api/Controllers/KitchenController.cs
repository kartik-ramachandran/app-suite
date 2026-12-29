using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using KitchenManager.Api.Data.Repositories;
using KitchenManager.Api.Services;
using System.Security.Claims;
using System.Text.Json;

namespace KitchenManager.Api.Controllers;

/// <summary>
/// Kitchen Intelligence: snap your fridge/groceries to build a pantry, get recipes you can
/// cook from what you have (tuned to cuisine, spice level, diet goal, and allergies), and
/// snap a plate for an estimated calorie/macro breakdown logged by day.
/// Calorie figures are rough estimates, NOT medical or dietary advice.
/// </summary>
[Authorize]
[ApiController]
[Route("api/kitchen")]
public class KitchenController : ControllerBase
{
    private readonly KitchenRepository _kitchen;
    private readonly KitchenAssistant _assistant;
    private readonly ILogger<KitchenController> _logger;
    private readonly KitchenManager.Api.Services.Security.SignedMediaUrls _media;

    private const int MaxImageChars = 3_000_000;
    private const int MaxPantryItems = 400;

    public KitchenController(KitchenRepository kitchen, KitchenAssistant assistant, ILogger<KitchenController> logger,
        KitchenManager.Api.Services.Security.SignedMediaUrls media)
    {
        _media = media;
        _kitchen = kitchen;
        _assistant = assistant;
        _logger = logger;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    private static string DayOrToday(string? date) =>
        System.Text.RegularExpressions.Regex.IsMatch(date ?? "", @"^\d{4}-\d{2}-\d{2}$") ? date! : DateTime.UtcNow.ToString("yyyy-MM-dd");

    // ── Preferences ────────────────────────────────────────────────────────────

    [HttpGet("prefs")]
    public async Task<IActionResult> GetPrefs()
    {
        var p = await _kitchen.GetPrefsAsync(UserId);
        return Ok(new
        {
            cuisines = p?.Cuisines ?? "",
            spiceLevel = p?.SpiceLevel ?? "",
            dietGoal = p?.DietGoal ?? "",
            allergies = p?.Allergies ?? ""
        });
    }

    [HttpPut("prefs")]
    public async Task<IActionResult> SavePrefs([FromBody] KitchenPrefsRequest req)
    {
        await _kitchen.SavePrefsAsync(UserId, req.Cuisines, req.SpiceLevel, req.DietGoal, req.Allergies);
        return Ok(new { message = "Saved." });
    }

    // ── Pantry ─────────────────────────────────────────────────────────────────

    [HttpGet("pantry")]
    public async Task<IActionResult> GetPantry([FromQuery] int skip = 0, [FromQuery] int take = Paging.DefaultTake) =>
        Ok(await _kitchen.GetPantryAsync(UserId, skip, take));

    [HttpPost("pantry/snap")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> SnapPantry([FromBody] KitchenImageRequest req)
    {
        // The result is saved for the user, so leaving the page must not cancel it.
        var ct = CancellationToken.None;
        if (string.IsNullOrWhiteSpace(req.ImageData))
            return BadRequest(new { message = "Add a photo of your fridge, pantry, or groceries." });
        if (req.ImageData.Length > MaxImageChars)
            return BadRequest(new { message = "That photo is too large — please try again." });
        if (!_assistant.CanReadPhotos)
            return StatusCode(503, new { message = "Image analysis is not available right now." });

        List<FoodItem> found;
        try { found = await _assistant.IdentifyPantryAsync(req.ImageData, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Pantry snap analysis failed");
            return StatusCode(500, new { message = "Could not read that photo — try a clearer one." });
        }

        var existing = await _kitchen.GetPantryNamesAsync(UserId, ct);
        var added = new List<object>();
        foreach (var item in found)
        {
            if (existing.Count >= MaxPantryItems) break;
            if (!existing.Add(item.Name.ToLowerInvariant())) continue;
            await _kitchen.AddPantryItemAsync(UserId, item.Name, item.Category, ct: ct);
            added.Add(new { name = item.Name, category = item.Category });
        }

        if (added.Count == 0)
            return Ok(new { added = Array.Empty<object>(), message = "No new food items spotted — try a clearer photo or add items manually." });

        var all = await _kitchen.GetAllPantryAsync(UserId, ct);
        return Ok(new { added, pantry = all });
    }

    /// <summary>
    /// Reads a grocery receipt: stocks the pantry AND records what it cost.
    ///
    /// One photo, two answers. A receipt already carries both facts, so making
    /// the user photograph it once for Kitchen and again for Bill Tracker is
    /// asking them to do the app's work. The spend is returned rather than
    /// written straight to Bills: shopping is not a recurring bill, and silently
    /// creating financial records from a pantry action would be a surprise.
    /// </summary>
    [HttpPost("pantry/receipt")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> ScanReceipt([FromBody] KitchenImageRequest req)
    {
        // The result is saved for the user, so leaving the page must not cancel it.
        var ct = CancellationToken.None;
        if (string.IsNullOrWhiteSpace(req.ImageData))
            return BadRequest(new { message = "No photo supplied." });
        if (!_assistant.CanReadPhotos)
            return StatusCode(503, new { message = "Image analysis is not available right now." });

        GroceryReceipt? receipt;
        try { receipt = await _assistant.ReadReceiptAsync(req.ImageData, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Receipt scan failed");
            return StatusCode(500, new { message = "Could not read that receipt." });
        }

        if (receipt == null)
            return BadRequest(new { message = "That doesn't look like a receipt - try a clear photo of the whole slip." });
        if (receipt.Items.Count == 0)
            return BadRequest(new { message = "No food items were readable on that receipt." });

        // Stock the pantry, skipping what is already there: a weekly shop
        // repeats most of the same items, and duplicate rows make the
        // "what can I cook?" match noisier without adding anything.
        var existing = await _kitchen.GetPantryNamesAsync(UserId, ct);
        var added = new List<string>();
        foreach (var (name, quantity) in receipt.Items)
        {
            if (!existing.Add(name.ToLowerInvariant())) continue;
            await _kitchen.AddPantryItemAsync(UserId, name, category: null, quantity, ct: ct);
            added.Add(name);
        }

        return Ok(new
        {
            added,
            skipped = receipt.Items.Count - added.Count,
            // Offered, not recorded. The client asks before writing to Bills.
            spend = receipt.Total > 0
                ? new { merchant = receipt.Merchant, total = receipt.Total, currency = receipt.Currency, date = receipt.Date }
                : null,
        });
    }

    [HttpPost("pantry")]
    public async Task<IActionResult> AddPantryItem([FromBody] PantryAddRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) return BadRequest(new { message = "Enter an item." });
        return Ok(await _kitchen.AddPantryItemAsync(UserId, req.Name.Trim(), KitchenAssistant.NormaliseCategory(req.Category),
            string.IsNullOrWhiteSpace(req.Quantity) ? null : req.Quantity.Trim(), req.CaloriesPer100g, req.Macros, req.ServingNote));
    }

    // Look up a food by name: canonical name, category, and nutrition facts for the add-item modal.
    [HttpPost("pantry/lookup")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> LookupFood([FromBody] PantryLookupRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
            return BadRequest(new { message = "Type a food or ingredient to look up." });
        if (!_assistant.CanAnswerText)
            return StatusCode(503, new { message = "Lookup is not available right now." });

        try
        {
            var name = req.Name.Trim();
            var food = await _assistant.LookupFoodAsync(name, ct);
            return food == null
                ? BadRequest(new { message = $"\"{name}\" doesn't look like a food item." })
                : Ok(food);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Pantry lookup failed for {Name}", req.Name);
            return StatusCode(500, new { message = "Lookup failed — you can still add the item without details." });
        }
    }

    [HttpDelete("pantry/{id:int}")]
    public async Task<IActionResult> DeletePantryItem(int id)
    {
        await _kitchen.DeletePantryItemAsync(UserId, id);
        return Ok(new { message = "Removed." });
    }

    [HttpDelete("pantry")]
    public async Task<IActionResult> ClearPantry()
    {
        await _kitchen.ClearPantryAsync(UserId);
        return Ok(new { message = "Pantry cleared." });
    }

    // ── Recipe suggestions ─────────────────────────────────────────────────────

    [HttpPost("recipes")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Recipes(CancellationToken ct)
    {
        var pantry = await _kitchen.GetAllPantryAsync(UserId, ct);
        if (pantry.Count < 2)
            return BadRequest(new { message = "Add a few ingredients first — snap your fridge or groceries." });

        // Reuse the traveller's saved dietary preferences as a hint when kitchen allergies are empty.
        var prefs = await _kitchen.GetPrefsAsync(UserId, ct);
        var dietaryHint = prefs?.Allergies ?? "";
        if (string.IsNullOrWhiteSpace(dietaryHint))
            dietaryHint = await _kitchen.GetTravelDietAsync(UserId, ct) ?? "";

        try
        {
            var recipes = await _assistant.SuggestRecipesAsync(pantry, prefs, dietaryHint, ct);
            var firstDish = recipes is { ValueKind: JsonValueKind.Array } list && list.GetArrayLength() > 0
                && list[0].TryGetProperty("title", out var title) ? title.GetString() : null;
            return Ok(new { recipes });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Recipe suggestion failed");
            return StatusCode(500, new { message = "Could not build recipes right now — try again." });
        }
    }

    // ── Shopping list ──────────────────────────────────────────────────────────

    [HttpGet("shopping")]
    public async Task<IActionResult> GetShopping([FromQuery] int skip = 0, [FromQuery] int take = Paging.DefaultTake) =>
        Ok(await _kitchen.GetShoppingAsync(UserId, skip, take));

    [HttpPost("shopping")]
    public async Task<IActionResult> AddShopping([FromBody] ShoppingAddRequest req)
    {
        // Accept a single name or a batch (e.g. a recipe's missing ingredients).
        var names = req.Names is { Count: > 0 } ? req.Names : new List<string> { req.Name ?? "" };
        var cleaned = names.Select(n => (n ?? "").Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (cleaned.Count == 0) return BadRequest(new { message = "Enter an item." });

        await _kitchen.AddShoppingAsync(UserId, cleaned);
        return Ok(await _kitchen.GetShoppingAsync(UserId));
    }

    [HttpPut("shopping/{id:int}")]
    public async Task<IActionResult> ToggleShopping(int id, [FromBody] ShoppingToggleRequest req)
    {
        await _kitchen.SetShoppingCheckedAsync(UserId, id, req.Checked);
        return Ok(new { message = "Updated." });
    }

    [HttpDelete("shopping/{id:int}")]
    public async Task<IActionResult> DeleteShopping(int id)
    {
        await _kitchen.DeleteShoppingAsync(UserId, id);
        return Ok(new { message = "Removed." });
    }

    // Clear all ticked-off items (or everything when all=true).
    [HttpPost("shopping/clear")]
    public async Task<IActionResult> ClearShopping([FromQuery] bool all = false)
    {
        await _kitchen.ClearShoppingAsync(UserId, all);
        return Ok(new { message = "Cleared." });
    }

    // ── Plate check (calorie/macro estimate) ───────────────────────────────────

    [HttpPost("plate")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Plate([FromBody] PlateRequest req)
    {
        // The result is saved for the user, so leaving the page must not cancel it.
        var ct = CancellationToken.None;
        if (string.IsNullOrWhiteSpace(req.ImageData))
            return BadRequest(new { message = "Add a photo of your plate." });
        if (req.ImageData.Length > MaxImageChars)
            return BadRequest(new { message = "That photo is too large — please try again." });
        if (!_assistant.CanReadPhotos)
            return StatusCode(503, new { message = "Image analysis is not available right now." });

        PlateEstimate? meal;
        try { meal = await _assistant.EstimatePlateAsync(req.ImageData, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Plate analysis failed");
            return StatusCode(500, new { message = "Could not read that plate — try a clearer photo." });
        }
        if (meal == null)
            return BadRequest(new { message = "That doesn't look like food — try a clear photo of your plate." });

        int? savedId = req.Log ? await _kitchen.LogMealAsync(UserId, DayOrToday(req.Date), meal, req.ImageData, ct) : null;


        return Ok(new
        {
            id = savedId, title = meal.Title, calories = meal.Calories, protein = meal.Protein, carbs = meal.Carbs, fat = meal.Fat,
            confidence = meal.Confidence, healthNote = meal.HealthNote, dishesJson = meal.DishesJson, logged = req.Log
        });
    }

    [HttpGet("meals")]
    public async Task<IActionResult> Meals([FromQuery] string? date, [FromQuery] bool includeImages = false,
        [FromQuery] int skip = 0, [FromQuery] int take = Paging.DefaultTake)
    {
        var rows = await _kitchen.GetMealsAsync(UserId, DayOrToday(date), includeImages, skip, take);
        foreach (var r in rows.Where(r => r.HasImage == 1))
            r.ImageUrl = _media.Sign($"/api/kitchen/meals/{r.Id}/image", "meal", r.Id, UserId);
        return Ok(rows);
    }

    /// <summary>One meal's photo: for the signed-in owner, or the holder of the signed <c>imageUrl</c>.</summary>
    [HttpGet("meals/{id:int}/image")]
    [AllowAnonymous, KitchenManager.Api.Services.Security.SignedUrlAccess]
    public async Task<IActionResult> GetMealImage(int id, [FromQuery] long exp, [FromQuery] string? sig) =>
        StoredImages.Serve(this, _media, "meal", id, await _kitchen.GetMealImageAsync(id), exp, sig);

    [HttpDelete("meals/{id:int}")]
    public async Task<IActionResult> DeleteMeal(int id)
    {
        await _kitchen.DeleteMealAsync(UserId, id);
        return Ok(new { message = "Deleted." });
    }
}

public class KitchenImageRequest { public string? ImageData { get; set; } }

public class PantryAddRequest
{
    public string? Name { get; set; }
    public string? Category { get; set; }
    public double? CaloriesPer100g { get; set; }
    public string? Macros { get; set; }
    public string? ServingNote { get; set; }
    public string? Quantity { get; set; }
}

public class PantryLookupRequest { public string? Name { get; set; } }

public class KitchenPrefsRequest
{
    public string? Cuisines { get; set; }
    public string? SpiceLevel { get; set; }
    public string? DietGoal { get; set; }
    public string? Allergies { get; set; }
}

public class PlateRequest
{
    public string? ImageData { get; set; }
    public bool Log { get; set; }
    public string? Date { get; set; }
}

public class ShoppingAddRequest
{
    public string? Name { get; set; }
    public List<string>? Names { get; set; }
}

public class ShoppingToggleRequest { public bool Checked { get; set; } }
