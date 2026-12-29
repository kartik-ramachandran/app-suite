using System.Text.Json;
using MeetingManager.Api.Data.Repositories;

namespace MeetingManager.Api.Services;

public sealed record FoodItem(string Name, string Category);
public sealed record GroceryReceipt(string Merchant, double Total, string Currency, string Date, List<(string Name, string Quantity)> Items);
public sealed record FoodFacts(string Name, string Category, double CaloriesPer100g, double Protein, double Carbs, double Fat, string ServingNote, string HealthNote);
public sealed record PlateEstimate(string Title, double Calories, double Protein, double Carbs, double Fat, string Confidence, string HealthNote, string DishesJson);

/// <summary>
/// The kitchen's AI calls: reading a fridge, a grocery receipt or a plate from a
/// photo, looking up a food, and suggesting recipes. Holds the prompts and turns
/// replies into typed results; it does no storage and knows nothing about HTTP.
/// Methods return null when the model says the input isn't what was asked for.
/// </summary>
public sealed class KitchenAssistant
{
    public static readonly string[] PantryCategories =
        { "produce", "dairy", "meat", "seafood", "grains", "legumes", "condiment", "spice", "baking", "frozen", "beverage", "other" };

    private readonly AzureVisionService _vision;
    private readonly ILogger<KitchenAssistant> _logger;

    public KitchenAssistant(AzureVisionService vision, ILogger<KitchenAssistant> logger)
    {
        _vision = vision;
        _logger = logger;
    }

    public bool CanReadPhotos => _vision.IsAvailable;
    public bool CanAnswerText => _vision.IsTextAvailable;

    /// <summary>One of <see cref="PantryCategories"/>; anything else becomes "other".</summary>
    public static string NormaliseCategory(string? category)
    {
        var c = (category ?? "other").ToLowerInvariant();
        return PantryCategories.Contains(c) ? c : "other";
    }

    /// <summary>Food items visible in a photo. An unparseable reply counts as none.</summary>
    public async Task<List<FoodItem>> IdentifyPantryAsync(string imageData, CancellationToken ct = default)
    {
        var raw = await _vision.AnalyzeAsync(imageData,
            $@"You identify food ingredients in a photo of a fridge, pantry, counter, or groceries.
Return ONLY JSON (no markdown fences):
{{ ""items"": [ {{ ""name"": ""generic food name, lowercase (e.g. eggs, tomatoes, cheddar cheese, olive oil)"", ""category"": ""one of: {string.Join(" | ", PantryCategories)}"" }} ] }}
List each distinct visible food item once. Use simple generic names, not brands. Max 40 items. Ignore non-food objects.
If no food is visible, return {{ ""items"": [] }}.",
            "List the food items you can see.", 1200, ct);

        var found = new List<FoodItem>();
        try
        {
            using var doc = JsonDocument.Parse(LlmJson.ExtractJsonBlock(raw));
            if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                foreach (var el in items.EnumerateArray())
                {
                    var name = Str(el, "name").Trim();
                    if (name.Length > 0) found.Add(new FoodItem(name, NormaliseCategory(Str(el, "category"))));
                }
        }
        catch (JsonException ex) { _logger.LogWarning(ex, "Pantry snap parse failed"); }
        return found;
    }

    /// <summary>Food items and the total from a grocery receipt; null when it isn't a receipt.</summary>
    public async Task<GroceryReceipt?> ReadReceiptAsync(string imageData, CancellationToken ct = default)
    {
        var raw = await _vision.AnalyzeAsync(imageData,
            @"This is a grocery receipt. Return ONLY JSON (no markdown fences):
{
  ""merchant"": ""shop name, or empty"",
  ""total"": 0.00,
  ""currency"": ""code or symbol as printed, or empty"",
  ""date"": ""yyyy-MM-dd if shown, else empty"",
  ""items"": [{ ""name"": ""food item, generic name without brand or size"", ""quantity"": ""as printed, or empty"" }]
}
List only FOOD and DRINK items - skip bags, loyalty lines, discounts and totals. Use the generic name (""tomatoes"", not ""ORG VINE TOM 400G""). If this is not a receipt, return {""error"":""not-receipt""}.",
            "Read this grocery receipt.", ct: ct);

        using var doc = JsonDocument.Parse(LlmJson.ExtractJsonBlock(raw));
        var root = doc.RootElement;
        if (Str(root, "error") == "not-receipt") return null;

        var items = new List<(string, string)>();
        if (root.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var el in arr.EnumerateArray())
            {
                var name = Str(el, "name").Trim();
                if (name.Length > 0) items.Add((name, Str(el, "quantity").Trim()));
            }
        return new GroceryReceipt(Str(root, "merchant"), Num(root, "total"), Str(root, "currency"), Str(root, "date"), items);
    }

    /// <summary>Category and nutrition for a food name; null when it isn't a food.</summary>
    public async Task<FoodFacts?> LookupFoodAsync(string name, CancellationToken ct = default)
    {
        var raw = await _vision.CompleteTextAsync(
            $@"You are a nutrition reference for common foods and ingredients. Return ONLY JSON (no markdown fences):
{{
  ""name"": ""canonical item name, lowercase (e.g. 'rolled oats', 'cheddar cheese')"",
  ""category"": ""one of: {string.Join(" | ", PantryCategories)}"",
  ""caloriesPer100g"": 0,
  ""protein"": 0,
  ""carbs"": 0,
  ""fat"": 0,
  ""servingNote"": ""typical serving and its calories, e.g. '1 medium banana (118g) ≈ 105 kcal'"",
  ""healthNote"": ""one short, factual note (fibre, sugar, sodium, good source of...)""
}}
Macros are grams per 100g; calories are kcal per 100g. Use typical published nutrition values.
If the input is not a food or drink, return {{""error"": ""not-food""}}.",
            $"Look up: {name}", 500, ct);

        using var doc = JsonDocument.Parse(LlmJson.ExtractJsonBlock(raw));
        var r = doc.RootElement;
        if (Str(r, "error") == "not-food") return null;
        return new FoodFacts(
            string.IsNullOrWhiteSpace(Str(r, "name")) ? name.ToLowerInvariant() : Str(r, "name"),
            NormaliseCategory(Str(r, "category")),
            Math.Round(Num(r, "caloriesPer100g")), Math.Round(Num(r, "protein"), 1), Math.Round(Num(r, "carbs"), 1), Math.Round(Num(r, "fat"), 1),
            Str(r, "servingNote"), Str(r, "healthNote"));
    }

    /// <summary>The model's recipes array as returned (the page renders it directly); null when it gave none.</summary>
    public async Task<JsonElement?> SuggestRecipesAsync(IReadOnlyList<PantryRow> pantry, KitchenPrefsRow? prefs, string dietaryHint, CancellationToken ct = default)
    {
        var ingredients = string.Join(", ", pantry.Select(p =>
            string.IsNullOrWhiteSpace(p.Quantity) ? p.Name : $"{p.Name} ({p.Quantity})"));
        var user = $@"INGREDIENTS I HAVE: {ingredients}
CUISINE PREFERENCES: {(string.IsNullOrWhiteSpace(prefs?.Cuisines) ? "any" : prefs!.Cuisines)}
SPICE TOLERANCE: {(string.IsNullOrWhiteSpace(prefs?.SpiceLevel) ? "no preference" : prefs!.SpiceLevel)}
DIET / HEALTH GOAL: {(string.IsNullOrWhiteSpace(prefs?.DietGoal) ? "balanced" : prefs!.DietGoal)}
ALLERGIES / MUST AVOID: {(string.IsNullOrWhiteSpace(dietaryHint) ? "none" : dietaryHint)}";

        var completion = await _vision.CompleteTextAsync(RecipePrompt, user, 2200, ct);
        using var doc = JsonDocument.Parse(LlmJson.ExtractJsonBlock(completion));
        return doc.RootElement.TryGetProperty("recipes", out var recipes) ? recipes.Clone() : null;
    }

    /// <summary>Calories and macros of a meal photo; null when it isn't food. An unparseable reply gives a blank estimate.</summary>
    public async Task<PlateEstimate?> EstimatePlateAsync(string imageData, CancellationToken ct = default)
    {
        var raw = await _vision.AnalyzeAsync(imageData,
            @"You estimate the nutrition of a meal from a photo. Return ONLY JSON (no markdown fences):
{
  ""title"": ""short meal name"",
  ""dishes"": [ { ""name"": ""component"", ""calories"": 0 } ],
  ""calories"": 0,
  ""protein"": 0,
  ""carbs"": 0,
  ""fat"": 0,
  ""confidence"": ""low | medium | high"",
  ""healthNote"": ""one friendly, non-judgmental tip (a healthier swap or a balance observation)""
}
Estimate typical portion sizes from the photo. Macros (protein/carbs/fat) are in grams; calories in kcal.
If the photo is not food, return { ""error"": ""not-food"" }.
These are rough estimates, not medical or dietary advice.",
            "Estimate the calories and macros of this meal.", 900, ct);
        try
        {
            using var doc = JsonDocument.Parse(LlmJson.ExtractJsonBlock(raw));
            var r = doc.RootElement;
            if (Str(r, "error") == "not-food") return null;
            return new PlateEstimate(
                string.IsNullOrWhiteSpace(Str(r, "title")) ? "Meal" : Str(r, "title"),
                Math.Round(Num(r, "calories")), Math.Round(Num(r, "protein")), Math.Round(Num(r, "carbs")), Math.Round(Num(r, "fat")),
                string.IsNullOrWhiteSpace(Str(r, "confidence")) ? "low" : Str(r, "confidence"), Str(r, "healthNote"),
                r.TryGetProperty("dishes", out var dishes) && dishes.ValueKind == JsonValueKind.Array ? dishes.GetRawText() : "[]");
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Plate parse failed");
            return new PlateEstimate("Meal", 0, 0, 0, 0, "low", "", "[]");
        }
    }

    private static string Str(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double Num(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    private const string RecipePrompt = @"You are a practical home-cooking assistant. Suggest real recipes the user can cook from the ingredients they have.
Return ONLY JSON (no markdown fences):
{
  ""recipes"": [
    {
      ""title"": ""dish name"",
      ""cuisine"": ""cuisine label"",
      ""minutes"": 30,
      ""spice"": ""mild | medium | hot"",
      ""calories"": 550,
      ""healthNote"": ""one short note tied to their diet goal (e.g. 'high in protein, light on carbs')"",
      ""uses"": [""ingredients they have that this recipe uses""],
      ""missing"": [""ingredients they'd need to buy — empty array if none""],
      ""steps"": [""brief step"", ""brief step""]
    }
  ]
}
Rules:
- Give 4-6 recipes. List recipes that need NO extra shopping (empty missing[]) FIRST, then ones needing 1-3 common extras.
- STRICTLY respect allergies/must-avoid — never include those ingredients.
- Match the spice tolerance and the diet/health goal (adjust portions/ingredients to fit the goal and note it in healthNote).
- Honour cuisine preferences when possible. Keep steps to 4-7 concise lines. Calories are a rough per-serving estimate.";
}
