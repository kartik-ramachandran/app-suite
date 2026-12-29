namespace AiUsage.Api.Features;

/// <summary>What a model costs, per million tokens, split by direction.</summary>
public sealed record ModelPrice(decimal InputPerMillion, decimal OutputPerMillion, string? Provider = null)
{
    /// <summary>Blended cost when only a total token count is known.</summary>
    public decimal Blended => (InputPerMillion + OutputPerMillion) / 2m;
}

/// <summary>
/// List prices used to ESTIMATE cost. They are list prices from the providers'
/// public price pages (Anthropic first-party rates; Bedrock, Vertex and Azure
/// can differ), reviewed <see cref="Reviewed"/>. Prices drift: users can add
/// their own prices per model in the app, which win over this table. A model
/// that matches nothing is counted at 0 and reported as unpriced.
/// </summary>
public static class ModelPricing
{
    public const string Reviewed = "December 2026";

    private static readonly Dictionary<string, ModelPrice> Table = new(StringComparer.OrdinalIgnoreCase)
    {
        // ── Anthropic (Claude) ──────────────────────────────────────────────
        ["claude-fable-5-2"] = new(8.00m, 40.00m, "Anthropic"),
        ["claude-mythos-5-2"] = new(8.00m, 40.00m, "Anthropic"),
        ["claude-fable-5-1"] = new(10.00m, 50.00m, "Anthropic"),
        ["claude-mythos-5-1"] = new(10.00m, 50.00m, "Anthropic"),
        ["claude-fable-5"] = new(10.00m, 50.00m, "Anthropic"),
        ["claude-opus-5-6"] = new(4.00m, 20.00m, "Anthropic"),
        ["claude-opus-5-5"] = new(4.00m, 20.00m, "Anthropic"),
        ["claude-opus-5"] = new(5.00m, 25.00m, "Anthropic"),
        ["claude-opus-4-8"] = new(5.00m, 25.00m, "Anthropic"),
        ["claude-opus-4-7"] = new(5.00m, 25.00m, "Anthropic"),
        ["claude-opus-4-6"] = new(5.00m, 25.00m, "Anthropic"),
        ["claude-opus-4-5"] = new(5.00m, 25.00m, "Anthropic"),
        ["claude-opus-4"] = new(15.00m, 75.00m, "Anthropic"),
        ["claude-sonnet-5-6"] = new(2.00m, 10.00m, "Anthropic"),
        ["claude-sonnet-5-5"] = new(2.00m, 10.00m, "Anthropic"),
        ["claude-sonnet-5"] = new(2.00m, 10.00m, "Anthropic"),
        ["claude-sonnet-4"] = new(3.00m, 15.00m, "Anthropic"),
        ["claude-haiku-5-5"] = new(0.10m, 0.50m, "Anthropic"),
        ["claude-haiku-4-5"] = new(1.00m, 5.00m, "Anthropic"),
        ["claude-3-7-sonnet"] = new(3.00m, 15.00m, "Anthropic"),
        ["claude-3-5-sonnet"] = new(3.00m, 15.00m, "Anthropic"),
        ["claude-3-5-haiku"] = new(0.80m, 4.00m, "Anthropic"),
        ["claude-3-opus"] = new(15.00m, 75.00m, "Anthropic"),
        ["claude-3-haiku"] = new(0.25m, 1.25m, "Anthropic"),

        // ── OpenAI (also Azure OpenAI deployments named after the model) ────
        ["gpt-5"] = new(1.25m, 10.00m, "OpenAI"),
        ["gpt-5-mini"] = new(0.25m, 2.00m, "OpenAI"),
        ["gpt-5-nano"] = new(0.05m, 0.40m, "OpenAI"),
        ["gpt-4.1"] = new(2.00m, 8.00m, "OpenAI"),
        ["gpt-4.1-mini"] = new(0.40m, 1.60m, "OpenAI"),
        ["gpt-4.1-nano"] = new(0.10m, 0.40m, "OpenAI"),
        ["gpt-4o"] = new(2.50m, 10.00m, "OpenAI"),
        ["gpt-4o-mini"] = new(0.15m, 0.60m, "OpenAI"),
        ["gpt-4-turbo"] = new(10.00m, 30.00m, "OpenAI"),
        ["gpt-4"] = new(30.00m, 60.00m, "OpenAI"),
        ["gpt-3.5-turbo"] = new(0.50m, 1.50m, "OpenAI"),
        ["o1"] = new(15.00m, 60.00m, "OpenAI"),
        ["o1-mini"] = new(1.10m, 4.40m, "OpenAI"),
        ["o3-mini"] = new(1.10m, 4.40m, "OpenAI"),

        // ── Google ──────────────────────────────────────────────────────────
        ["gemini-2.0-flash"] = new(0.10m, 0.40m, "Google"),
        ["gemini-1.5-pro"] = new(1.25m, 5.00m, "Google"),
        ["gemini-1.5-flash"] = new(0.075m, 0.30m, "Google"),

        // ── Amazon Bedrock ──────────────────────────────────────────────────
        ["amazon.nova-pro-v1:0"] = new(0.80m, 3.20m, "AmazonBedrock"),
        ["amazon.nova-lite-v1:0"] = new(0.06m, 0.24m, "AmazonBedrock"),
        ["amazon.nova-micro-v1:0"] = new(0.035m, 0.14m, "AmazonBedrock"),
        ["meta.llama3-70b-instruct-v1:0"] = new(2.65m, 3.50m, "AmazonBedrock"),
        ["mistral.mistral-large-2407-v1:0"] = new(2.00m, 6.00m, "AmazonBedrock"),
    };

    public static IReadOnlyDictionary<string, ModelPrice> All => Table;

    /// <summary>Local models (Ollama) cost nothing per token.</summary>
    public static bool IsLocal(string? model, string? provider) =>
        string.Equals(provider, "Ollama", StringComparison.OrdinalIgnoreCase)
        || (model != null && model.StartsWith("ollama/", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The price of a model id: the user's own prices first, then the table.
    /// Exact match, else the longest known name contained in the id, so
    /// "anthropic.claude-sonnet-5-6-v1:0" or a dated id still prices.
    /// </summary>
    public static ModelPrice? Lookup(string? model, string? provider, IReadOnlyDictionary<string, ModelPrice>? own = null)
    {
        if (IsLocal(model, provider)) return new ModelPrice(0m, 0m, "Ollama");
        if (string.IsNullOrWhiteSpace(model)) return null;
        foreach (var table in new[] { own, (IReadOnlyDictionary<string, ModelPrice>)Table })
        {
            if (table == null || table.Count == 0) continue;
            if (table.TryGetValue(model, out var exact)) return exact;
            var match = table.Keys.Where(k => model.Contains(k, StringComparison.OrdinalIgnoreCase)).OrderByDescending(k => k.Length).FirstOrDefault();
            if (match != null) return table[match];
        }
        return null;
    }

    /// <summary>Estimated USD: the input/output split when known, otherwise the blended rate on the total.</summary>
    public static decimal Estimate(ModelPrice? price, long totalTokens, long inputTokens, long outputTokens)
    {
        if (price == null) return 0m;
        if (inputTokens > 0 || outputTokens > 0)
        {
            var rest = Math.Max(0, totalTokens - inputTokens - outputTokens);   // e.g. reasoning tokens counted only in the total
            return Math.Round((price.InputPerMillion * inputTokens + price.OutputPerMillion * (outputTokens + rest)) / 1_000_000m, 6);
        }
        return Math.Round(price.Blended * totalTokens / 1_000_000m, 6);
    }
}
