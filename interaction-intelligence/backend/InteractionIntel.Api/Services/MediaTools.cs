using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace InteractionIntel.Api.Services;

/// <summary>
/// ffmpeg / ffprobe for recordings: make browser recordings seekable, take a
/// thumbnail, read duration and size, pull the audio out for speech-to-text,
/// cut and convert to MP4. Everything degrades gracefully when ffmpeg isn't
/// installed: recordings still save and play, and <see cref="Available"/>
/// tells the page what's missing.
/// </summary>
public class MediaTools
{
    private readonly string _ffmpeg;
    private readonly string _ffprobe;
    private readonly ILogger<MediaTools> _logger;
    private bool? _available;

    public MediaTools(IConfiguration config, ILogger<MediaTools> logger)
    {
        _ffmpeg = config["Tools:Ffmpeg:Path"] ?? "ffmpeg";
        _ffprobe = config["Tools:Ffprobe:Path"]
            ?? (config["Tools:Ffmpeg:Path"] is { Length: > 0 } p
                ? Path.Combine(Path.GetDirectoryName(p) ?? "", OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe")
                : "ffprobe");
        _logger = logger;
    }

    public bool Available
    {
        get
        {
            if (_available is bool known) return known;
            try
            {
                var (code, _, _) = RunAsync(_ffmpeg, new[] { "-hide_banner", "-version" }, TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                _available = code == 0;
            }
            catch { _available = false; }
            return _available.Value;
        }
    }

    public record Probe(double Duration, int Width, int Height, bool HasAudio);

    public async Task<Probe?> ProbeAsync(string path)
    {
        if (!Available) return null;
        try
        {
            var (code, stdout, _) = await RunAsync(_ffprobe, new[]
            {
                "-v", "error", "-show_entries", "format=duration:stream=codec_type,width,height",
                "-of", "default=noprint_wrappers=1", path
            }, TimeSpan.FromMinutes(1));
            if (code != 0) return null;
            double duration = 0; int w = 0, h = 0; var audio = false;
            foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var kv = line.Split('=', 2);
                if (kv.Length != 2) continue;
                switch (kv[0])
                {
                    case "duration": double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out duration); break;
                    case "width": if (w == 0) int.TryParse(kv[1], out w); break;
                    case "height": if (h == 0) int.TryParse(kv[1], out h); break;
                    case "codec_type": if (kv[1] == "audio") audio = true; break;
                }
            }
            return new Probe(duration, w, h, audio);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ffprobe failed for {Path}", path);
            return null;
        }
    }

    /// <summary>
    /// Browser recordings (MediaRecorder WebM) carry no duration or seek index,
    /// so players can't show a length or jump around. A stream copy writes both
    /// without re-encoding — fast, and the picture is untouched.
    /// </summary>
    public async Task<bool> MakeSeekableAsync(string input, string output)
    {
        if (!Available) return false;
        var (code, _, err) = await RunAsync(_ffmpeg, new[] { "-y", "-hide_banner", "-loglevel", "error", "-i", input, "-c", "copy", output }, TimeSpan.FromMinutes(10));
        if (code != 0) _logger.LogWarning("Remux failed: {Err}", Tail(err));
        return code == 0 && File.Exists(output) && new FileInfo(output).Length > 0;
    }

    public async Task<bool> PosterAsync(string input, string output, double at)
    {
        if (!Available) return false;
        var (code, _, err) = await RunAsync(_ffmpeg, new[]
        {
            "-y", "-hide_banner", "-loglevel", "error", "-ss", Sec(at), "-i", input,
            "-frames:v", "1", "-vf", "scale='min(960,iw)':-2", "-q:v", "4", output
        }, TimeSpan.FromMinutes(2));
        if (code != 0) _logger.LogWarning("Poster failed: {Err}", Tail(err));
        return code == 0 && File.Exists(output);
    }

    /// <summary>Mono 16 kHz audio for speech-to-text: mp3 (small, for online services) or 16-bit WAV (for Windows speech).</summary>
    public async Task<bool> ExtractAudioAsync(string input, string output, bool wav, double? start = null, double? length = null)
    {
        if (!Available) return false;
        var args = new List<string> { "-y", "-hide_banner", "-loglevel", "error" };
        if (start is > 0) { args.Add("-ss"); args.Add(Sec(start.Value)); }
        args.AddRange(new[] { "-i", input });
        if (length is > 0) { args.Add("-t"); args.Add(Sec(length.Value)); }
        args.AddRange(new[] { "-vn", "-ac", "1", "-ar", "16000" });
        if (wav) args.AddRange(new[] { "-c:a", "pcm_s16le", "-f", "wav" });
        else args.AddRange(new[] { "-b:a", "32k" });
        args.Add(output);
        var (code, _, err) = await RunAsync(_ffmpeg, args, TimeSpan.FromMinutes(20));
        if (code != 0) _logger.LogWarning("Audio extraction failed: {Err}", Tail(err));
        return code == 0 && File.Exists(output) && new FileInfo(output).Length > 1024;
    }

    /// <summary>H.264 + AAC MP4 that plays everywhere (email, phones, slides), cut to the trim range.</summary>
    public async Task<bool> ToMp4Async(string input, string output, double? start, double? end, bool hasAudio)
    {
        if (!Available) return false;
        var args = new List<string> { "-y", "-hide_banner", "-loglevel", "error" };
        if (start is > 0) { args.Add("-ss"); args.Add(Sec(start.Value)); }
        args.AddRange(new[] { "-i", input });
        if (end is > 0) { args.Add("-t"); args.Add(Sec(end.Value - (start ?? 0))); }
        args.AddRange(new[]
        {
            "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2", "-c:v", "libx264", "-preset", "veryfast", "-crf", "23",
            "-pix_fmt", "yuv420p", "-movflags", "+faststart"
        });
        if (hasAudio) args.AddRange(new[] { "-c:a", "aac", "-b:a", "128k" }); else args.Add("-an");
        args.Add(output);
        var (code, _, err) = await RunAsync(_ffmpeg, args, TimeSpan.FromHours(1));
        if (code != 0) _logger.LogWarning("MP4 export failed: {Err}", Tail(err));
        return code == 0 && File.Exists(output) && new FileInfo(output).Length > 0;
    }

    private static string Sec(double s) => Math.Max(0, s).ToString("0.###", CultureInfo.InvariantCulture);
    private static string Tail(string s) => s.Length > 600 ? s[^600..] : s;

    private static async Task<(int Code, string Out, string Err)> RunAsync(string file, IEnumerable<string> args, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {file}.");
        var so = new StringBuilder(); var se = new StringBuilder();
        var outTask = Task.Run(async () => { string? l; while ((l = await p.StandardOutput.ReadLineAsync()) != null) so.AppendLine(l); });
        var errTask = Task.Run(async () => { string? l; while ((l = await p.StandardError.ReadLineAsync()) != null) se.AppendLine(l); });
        using var cts = new CancellationTokenSource(timeout);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } return (-1, so.ToString(), "timed out"); }
        await Task.WhenAll(outTask, errTask);
        return (p.ExitCode, so.ToString(), se.ToString());
    }
}
