namespace InteractionIntel.Api.Services;

/// <summary>
/// No configured AI provider could serve the request: none is configured,
/// none supports what was asked (e.g. images), or every one that was tried
/// failed. The global exception handler maps it to 503 with
/// <c>{ "error": message }</c>, so an outage is reported as an outage instead
/// of canned text that looks like a real answer.
/// </summary>
public sealed class AIProviderUnavailableException : Exception
{
    public AIProviderUnavailableException(string message, Exception? inner = null) : base(message, inner) { }

    /// <summary>Provider name → the error it failed with (empty when none was even attempted).</summary>
    public IReadOnlyDictionary<string, string> Failures { get; init; } = new Dictionary<string, string>();

    public static AIProviderUnavailableException NoneConfigured(string what = "AI") =>
        new($"No {what} provider is configured on this server. Add a key for Claude, Azure OpenAI or OpenAI, or turn on Ollama (App Launcher settings, or appsettings.json).");

    public static AIProviderUnavailableException NoVision() =>
        new("None of the configured AI providers can read images. Configure Claude, Azure OpenAI, OpenAI, or an Ollama vision model.");
}
