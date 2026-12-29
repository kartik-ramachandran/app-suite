using Azure;
using Azure.AI.OpenAI;
using OpenAI.Audio;
using JobHunt.Api.Services;

namespace JobHunt.Api.Features;

/// <summary>
/// Speech to text for spoken practice answers: OpenAI's whisper-1 when an OpenAI
/// key is set, or an Azure OpenAI whisper deployment (AzureOpenAI:WhisperDeployment).
/// Claude and Ollama have no speech-to-text, so without either the page asks for a
/// typed answer instead. Audio is transcribed in memory and never stored.
/// </summary>
public sealed class Transcriber
{
    public const string NotSetUp = "Spoken answers need speech-to-text: an OpenAI key, or an Azure OpenAI whisper deployment, in Atrium's AI settings. Type your answer instead.";
    private readonly IConfiguration _config;
    private readonly ILogger<Transcriber> _logger;

    public Transcriber(IConfiguration config, ILogger<Transcriber> logger) { _config = config; _logger = logger; }

    private string? OpenAiKey => Blank(_config["OpenAI:ApiKey"]);
    private string? AzureWhisper => Blank(_config["AzureOpenAI:WhisperDeployment"]);
    private bool AzureReady => AzureWhisper != null && Blank(_config["AzureOpenAI:Endpoint"]) != null && Blank(_config["AzureOpenAI:ApiKey"]) != null;
    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public bool IsAvailable => OpenAiKey != null || AzureReady;

    public async Task<string> TranscribeAsync(Stream audio, string fileName, CancellationToken ct)
    {
        if (!IsAvailable) throw new UserFacingException(NotSetUp);
        try
        {
            AudioClient client = OpenAiKey != null
                ? new AudioClient("whisper-1", OpenAiKey)
                : new AzureOpenAIClient(new Uri(_config["AzureOpenAI:Endpoint"]!), new AzureKeyCredential(_config["AzureOpenAI:ApiKey"]!)).GetAudioClient(AzureWhisper);
            var result = await client.TranscribeAudioAsync(audio, fileName, cancellationToken: ct);
            return result.Value.Text?.Trim() ?? "";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Transcription failed");
            throw new UserFacingException("That recording couldn't be transcribed. Try again, or type your answer.", ex);
        }
    }
}
