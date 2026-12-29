using Azure.AI.OpenAI.Chat;
using OpenAI.Chat;

namespace InteractionIntel.Api.Services;

/// <summary>
/// Builds ChatCompletionOptions that work on both classic models (gpt-4x) and
/// new-generation ones (gpt-5x, o-series). The new models reject the legacy
/// max_tokens property (they require max_completion_tokens) and only support
/// the default temperature, so options must be shaped per model. Use
/// <see cref="For"/> for every Azure-bound request and <see cref="ForOpenAI"/>
/// for the OpenAI API; both apply the same rule.
/// </summary>
public static class AzureChatOptions
{
    /// <summary>
    /// <c>AzureOpenAI:NewGenerationModel</c>: true/false forces the behaviour for
    /// the Azure deployment (whose name is free-form and may not reveal the
    /// model); null (default) auto-detects from the deployment name.
    /// </summary>
    public static bool? NewGenerationOverride { get; set; }

    /// <summary>The shared rule: does this model name look like gpt-5x / o-series?</summary>
    public static bool LooksNewGeneration(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return false;
        var m = model.Trim();
        var slash = m.LastIndexOf('/');
        if (slash >= 0) m = m[(slash + 1)..];
        return m.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase)
               || m.StartsWith("o1", StringComparison.OrdinalIgnoreCase)
               || m.StartsWith("o3", StringComparison.OrdinalIgnoreCase)
               || m.StartsWith("o4", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Azure deployments: the configured override wins, else auto-detect.</summary>
    public static bool IsNewGeneration(string? deployment) =>
        NewGenerationOverride ?? LooksNewGeneration(deployment);

    public static ChatCompletionOptions For(string? deployment, int? maxOutputTokens = null, float? temperature = null)
    {
        var options = new ChatCompletionOptions();
        var newGen = IsNewGeneration(deployment);

        if (maxOutputTokens is int max)
        {
            options.MaxOutputTokenCount = max;
            if (newGen)
            {
                // Azure SDK serializes MaxOutputTokenCount as legacy max_tokens unless
                // this opt-in flips it to max_completion_tokens (required by gpt-5x/o*).
#pragma warning disable AOAI001
                options.SetNewMaxCompletionTokensPropertyEnabled(true);
#pragma warning restore AOAI001
            }
        }

        // New-generation models only accept the default temperature.
        if (temperature is float t && !newGen)
            options.Temperature = t;

        return options;
    }

    /// <summary>
    /// OpenAI API (not Azure): the OpenAI SDK already sends max_completion_tokens,
    /// so only the temperature rule applies.
    /// </summary>
    public static ChatCompletionOptions ForOpenAI(string? model, int? maxOutputTokens = null, float? temperature = null)
    {
        var options = new ChatCompletionOptions();
        if (maxOutputTokens is int max) options.MaxOutputTokenCount = max;
        if (temperature is float t && !LooksNewGeneration(model)) options.Temperature = t;
        return options;
    }
}
