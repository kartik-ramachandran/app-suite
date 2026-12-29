using System.Globalization;
using System.Net.Http.Headers;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace InteractionIntel.Api.Services;

/// <summary>One stretch of speech, in seconds from the start of the recording.</summary>
public record SpeechSegment(double Start, double End, int Speaker, string Text);

public record TranscriptionResult(string Engine, List<SpeechSegment> Segments);

/// <summary>
/// Speech-to-text with timestamps, from whichever service this computer has:
///   1. Azure AI Speech (AzureSpeech:SubscriptionKey) — best, with speakers.
///   2. OpenAI (OpenAI:ApiKey) — whisper-1, long files in 10-minute parts.
///   3. Windows' own speech recognition — offline and free, basic accuracy,
///      English only on most computers.
/// Needs ffmpeg to pull the audio out of a video.
/// </summary>
public class SpeechTranscriber
{
    private readonly IConfiguration _config;
    private readonly IHttpClientFactory _http;
    private readonly MediaTools _media;
    private readonly ILogger<SpeechTranscriber> _logger;

    public SpeechTranscriber(IConfiguration config, IHttpClientFactory http, MediaTools media, ILogger<SpeechTranscriber> logger)
    {
        _config = config; _http = http; _media = media; _logger = logger;
    }

    private string? AzureKey => Blank(_config["AzureSpeech:SubscriptionKey"]);
    private string? OpenAiKey => Blank(_config["OpenAI:ApiKey"]);
    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>The service that would be used, in plain words; null when none can work.</summary>
    public string? EngineName()
    {
        if (!_media.Available) return null;
        if (AzureKey != null) return "Azure AI Speech";
        if (OpenAiKey != null) return "OpenAI";
        if (OperatingSystem.IsWindows() && WindowsSpeechAvailable()) return "Windows speech (on this computer)";
        return null;
    }

    public string WhyUnavailable() => !_media.Available
        ? "Transcripts need ffmpeg, a free tool for audio and video. Install it (winget install ffmpeg) and restart this app."
        : "No speech-to-text service is set up. Add an OpenAI key in Atrium's AI settings, or an Azure Speech key.";

    public async Task<TranscriptionResult> TranscribeAsync(string mediaPath, CancellationToken ct = default)
    {
        var engine = EngineName() ?? throw new InvalidOperationException(WhyUnavailable());
        var work = Directory.CreateTempSubdirectory("signal-stt-");
        try
        {
            if (engine == "Azure AI Speech")
            {
                var mp3 = Path.Combine(work.FullName, "audio.mp3");
                if (!await _media.ExtractAudioAsync(mediaPath, mp3, wav: false))
                    throw new InvalidOperationException("This recording has no sound to transcribe.");
                return new(engine, await AzureAsync(mp3, ct));
            }
            if (engine == "OpenAI")
                return new(engine, await OpenAiAsync(mediaPath, work.FullName, ct));

            var wav = Path.Combine(work.FullName, "audio.wav");
            if (!await _media.ExtractAudioAsync(mediaPath, wav, wav: true))
                throw new InvalidOperationException("This recording has no sound to transcribe.");
            if (!OperatingSystem.IsWindows()) throw new InvalidOperationException(WhyUnavailable());
            return new(engine, await WindowsAsync(wav, ct));
        }
        finally
        {
            try { work.Delete(true); } catch { /* best effort */ }
        }
    }

    /// <summary>"Speaker N: …" turns, the plain transcript the Signal analysis tools read.</summary>
    public static string ToPlainTranscript(IEnumerable<SpeechSegment> segments)
    {
        var sb = new StringBuilder();
        var current = int.MinValue;
        foreach (var s in segments)
        {
            var speaker = s.Speaker > 0 ? s.Speaker : 1;
            if (speaker != current)
            {
                if (sb.Length > 0) sb.Append("\n\n");
                sb.Append("Speaker ").Append(speaker).Append(": ");
                current = speaker;
            }
            else sb.Append(' ');
            sb.Append(s.Text);
        }
        return sb.ToString().Trim();
    }

    // ── Azure AI Speech (fast transcription, diarized) ──────────────────────
    private async Task<List<SpeechSegment>> AzureAsync(string mp3, CancellationToken ct)
    {
        var region = _config["AzureSpeech:Region"] ?? "eastus";
        var language = _config["AzureSpeech:SttLanguage"] ?? "en-US";
        var http = _http.CreateClient();
        http.Timeout = TimeSpan.FromMinutes(15);
        using var form = new MultipartFormDataContent();
        var audio = new ByteArrayContent(await File.ReadAllBytesAsync(mp3, ct));
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg");
        form.Add(audio, "audio", "audio.mp3");
        form.Add(new StringContent(JsonSerializer.Serialize(new
        {
            locales = new[] { language },
            profanityFilterMode = "Masked",
            diarization = new { maxSpeakers = 8, enabled = true },
        }), Encoding.UTF8, "application/json"), "definition");
        using var req = new HttpRequestMessage(HttpMethod.Post,
            $"https://{region}.api.cognitive.microsoft.com/speechtotext/transcriptions:transcribe?api-version=2024-11-15") { Content = form };
        req.Headers.Add("Ocp-Apim-Subscription-Key", AzureKey);
        using var res = await http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            _logger.LogWarning("Azure Speech failed ({Status}): {Body}", (int)res.StatusCode, body);
            throw new InvalidOperationException((int)res.StatusCode is 401 or 403
                ? "Azure Speech didn't accept the key. Check the Azure Speech key and region."
                : $"Azure Speech couldn't transcribe this ({(int)res.StatusCode}).");
        }
        using var doc = JsonDocument.Parse(body);
        var list = new List<SpeechSegment>();
        if (doc.RootElement.TryGetProperty("phrases", out var phrases) && phrases.ValueKind == JsonValueKind.Array)
            foreach (var p in phrases.EnumerateArray())
            {
                var text = p.TryGetProperty("text", out var t) ? t.GetString() : null;
                if (string.IsNullOrWhiteSpace(text)) continue;
                var off = p.TryGetProperty("offsetMilliseconds", out var o) && o.ValueKind == JsonValueKind.Number ? o.GetDouble() : 0;
                var dur = p.TryGetProperty("durationMilliseconds", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;
                var spk = p.TryGetProperty("speaker", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 0;
                list.Add(new(off / 1000, (off + dur) / 1000, spk, text.Trim()));
            }
        return list.OrderBy(x => x.Start).ToList();
    }

    // ── OpenAI whisper-1 (25 MB per request → 10-minute parts) ──────────────
    private async Task<List<SpeechSegment>> OpenAiAsync(string mediaPath, string work, CancellationToken ct)
    {
        const double part = 600;
        var probe = await _media.ProbeAsync(mediaPath);
        var total = probe?.Duration ?? 0;
        var list = new List<SpeechSegment>();
        var http = _http.CreateClient();
        http.Timeout = TimeSpan.FromMinutes(10);
        for (double start = 0, i = 0; start == 0 || start < total; start += part, i++)
        {
            var mp3 = Path.Combine(work, $"part{i}.mp3");
            if (!await _media.ExtractAudioAsync(mediaPath, mp3, wav: false, start, part))
            {
                if (start == 0) throw new InvalidOperationException("This recording has no sound to transcribe.");
                break;
            }
            using var form = new MultipartFormDataContent();
            var audio = new ByteArrayContent(await File.ReadAllBytesAsync(mp3, ct));
            audio.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg");
            form.Add(audio, "file", "audio.mp3");
            form.Add(new StringContent("whisper-1"), "model");
            form.Add(new StringContent("verbose_json"), "response_format");
            form.Add(new StringContent("segment"), "timestamp_granularities[]");
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/audio/transcriptions") { Content = form };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", OpenAiKey);
            using var res = await http.SendAsync(req, ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                _logger.LogWarning("OpenAI transcription failed ({Status}): {Body}", (int)res.StatusCode, body);
                throw new InvalidOperationException((int)res.StatusCode switch
                {
                    401 => "OpenAI didn't accept the key. Check it in Atrium's AI settings.",
                    429 => "OpenAI says the account is out of credit or busy. Add credit, or try again in a minute.",
                    _ => $"OpenAI couldn't transcribe this ({(int)res.StatusCode}).",
                });
            }
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("segments", out var segs) && segs.ValueKind == JsonValueKind.Array)
                foreach (var s in segs.EnumerateArray())
                {
                    var text = s.GetProperty("text").GetString()?.Trim();
                    if (string.IsNullOrEmpty(text)) continue;
                    list.Add(new(start + s.GetProperty("start").GetDouble(), start + s.GetProperty("end").GetDouble(), 1, text));
                }
            else if (doc.RootElement.TryGetProperty("text", out var whole) && !string.IsNullOrWhiteSpace(whole.GetString()))
                list.Add(new(start, Math.Min(total, start + part), 1, whole.GetString()!.Trim()));
            if (total <= 0) break;
        }
        return list;
    }

    // ── Windows speech recognition (offline) ────────────────────────────────
    private static bool? _windowsSpeech;

    private static bool WindowsSpeechAvailable()
    {
        if (_windowsSpeech is bool known) return known;
        try { _windowsSpeech = OperatingSystem.IsWindows() && HasRecognizer(); }
        catch { _windowsSpeech = false; }
        return _windowsSpeech.Value;
    }

    [SupportedOSPlatform("windows")]
    private static bool HasRecognizer() => System.Speech.Recognition.SpeechRecognitionEngine.InstalledRecognizers().Count > 0;

    [SupportedOSPlatform("windows")]
    private Task<List<SpeechSegment>> WindowsAsync(string wav, CancellationToken ct) => Task.Run(() =>
    {
        var recognizers = System.Speech.Recognition.SpeechRecognitionEngine.InstalledRecognizers();
        var info = recognizers.FirstOrDefault(r => r.Culture.Name == CultureInfo.CurrentUICulture.Name)
                   ?? recognizers.FirstOrDefault(r => r.Culture.TwoLetterISOLanguageName == "en")
                   ?? recognizers.First();
        using var engine = new System.Speech.Recognition.SpeechRecognitionEngine(info);
        engine.LoadGrammar(new System.Speech.Recognition.DictationGrammar());
        engine.SetInputToWaveFile(wav);
        var list = new List<SpeechSegment>();
        var done = new ManualResetEventSlim();
        engine.SpeechRecognized += (_, e) =>
        {
            var text = e.Result.Text?.Trim();
            if (string.IsNullOrEmpty(text) || e.Result.Audio == null) return;
            var at = e.Result.Audio.AudioPosition.TotalSeconds;
            lock (list) list.Add(new(at, at + e.Result.Audio.Duration.TotalSeconds, 1, text));
        };
        engine.RecognizeCompleted += (_, _) => done.Set();
        engine.RecognizeAsync(System.Speech.Recognition.RecognizeMode.Multiple);
        // A file is read faster than real time; allow generously before giving up.
        var limit = TimeSpan.FromSeconds(Math.Max(120, new FileInfo(wav).Length / 32000.0 * 2));
        if (!done.Wait(limit, ct)) { engine.RecognizeAsyncCancel(); done.Wait(TimeSpan.FromSeconds(5)); }
        lock (list) return SentenceCase(list.OrderBy(x => x.Start).ToList());
    }, ct);

    private static List<SpeechSegment> SentenceCase(List<SpeechSegment> list) =>
        list.Select(s => s with { Text = char.ToUpper(s.Text[0], CultureInfo.InvariantCulture) + s.Text[1..] + (".?!".Contains(s.Text[^1]) ? "" : ".") }).ToList();
}
