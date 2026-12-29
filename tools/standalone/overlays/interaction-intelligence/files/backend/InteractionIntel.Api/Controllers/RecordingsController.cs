using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using InteractionIntel.Api.Data;
using InteractionIntel.Api.Models;
using InteractionIntel.Api.Services;
using InteractionIntel.Api.Services.Security;

namespace InteractionIntel.Api.Controllers;

/// <summary>
/// Signal's recorder library: screen/camera recordings and screenshots, each
/// with a timestamped transcript, an AI read-out (title, summary, chapters,
/// action items), questions, comments, a non-destructive trim, and exports
/// (MP4, a self-contained share page, the original file).
/// &lt;video&gt;, &lt;img&gt; and download links can't send an Authorization header, so
/// each recording comes with signed URLs: every one opens a single part of a
/// single recording and expires (see <see cref="SignedMediaUrls"/>).
/// </summary>
[ApiController]
[Route("api/recordings")]
[Authorize]
public class RecordingsController : ControllerBase
{
    private const string ModuleName = "interaction-intelligence";
    private const long MaxBytes = 4L * 1024 * 1024 * 1024; // 4 GB

    private readonly PromptDbContext _db;
    private readonly RecordingService _svc;
    private readonly MediaTools _media;
    private readonly SpeechTranscriber _stt;
    private readonly JobLogService _jobs;
    private readonly SignedMediaUrls _urls;
    private readonly ILogger<RecordingsController> _logger;

    public RecordingsController(PromptDbContext db, RecordingService svc, MediaTools media, SpeechTranscriber stt, JobLogService jobs, SignedMediaUrls urls, ILogger<RecordingsController> logger)
    {
        _db = db; _svc = svc; _media = media; _stt = stt; _jobs = jobs; _urls = urls; _logger = logger;
    }

    private string UserId => User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? string.Empty;

    private Task<Recording?> FindAsync(string id) =>
        _db.Recordings.FirstOrDefaultAsync(r => r.Id == id && r.UserId == UserId);

    /// <summary>Long enough to watch a recording with the page left open.</summary>
    private static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(12);

    private string Link(Recording r, string part) =>
        _urls.Sign($"/api/recordings/{r.Id}/{part}", $"recording:{r.Id}:{part}", 0, r.UserId, LinkLifetime);

    /// <summary>The recording, for its signed-in owner or the holder of a signed link to this part of it.</summary>
    private async Task<Recording?> FindForLinkAsync(string id, string part, long exp, string? sig)
    {
        var r = await _db.Recordings.FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return null;
        var isOwner = User.Identity?.IsAuthenticated == true && UserId == r.UserId;
        return isOwner || _urls.Verify($"recording:{r.Id}:{part}", 0, r.UserId, exp, sig) ? r : null;
    }

    /// <summary>The stored type came from the client: only pictures, video and audio a browser
    /// can't run as a page are shown inline (an SVG or HTML file could hold script).</summary>
    private static string InlineType(string type) =>
        type is "image/png" or "image/jpeg" or "image/gif" or "image/webp" || type.StartsWith("video/") || type.StartsWith("audio/")
            ? type : "application/octet-stream";

    /// <summary>What this computer can do, in plain words, so the page can say what's missing.</summary>
    [HttpGet("capabilities")]
    public IActionResult Capabilities() => Ok(new
    {
        mediaTools = _media.Available,
        transcription = _stt.EngineName(),
        transcriptionHelp = _stt.EngineName() is null ? _stt.WhyUnavailable() : null,
        mp4 = _media.Available,
        folder = _svc.Root,
    });

    [HttpGet]
    public async Task<IActionResult> List()
    {
        var items = await _db.Recordings.AsNoTracking().Where(r => r.UserId == UserId).ToListAsync();
        return Ok(items.OrderByDescending(r => r.CreatedAt).Select(r => Dto(r, full: false)));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Get(string id)
    {
        var r = await FindAsync(id);
        return r is null ? NotFound(new { error = "That recording isn't here any more." }) : Ok(Dto(r, full: true));
    }

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxBytes + 10_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxBytes + 10_000_000)]
    public async Task<IActionResult> Upload(IFormFile? file, [FromForm] string? title, [FromForm] string? notes,
        [FromForm] string? source, [FromForm] double durationSeconds, [FromForm] int width, [FromForm] int height)
    {
        if (file is null || file.Length == 0) return BadRequest(new { error = "There was nothing to save — the recording is empty." });
        var type = string.IsNullOrWhiteSpace(file.ContentType) ? "video/webm" : file.ContentType.Split(';')[0].Trim().ToLowerInvariant();
        var isImage = type.StartsWith("image/");
        if (!isImage && !type.StartsWith("video/") && !type.StartsWith("audio/"))
            return BadRequest(new { error = "Only videos, audio and pictures can go in the library." });

        var r = new Recording
        {
            UserId = UserId,
            Title = Clean(title, 200) ?? (isImage ? $"Screenshot {DateTime.Now:d MMM, HH:mm}" : $"Recording {DateTime.Now:d MMM, HH:mm}"),
            Notes = Clean(notes, 4000),
            Kind = isImage ? "screenshot" : "video",
            Source = Clean(source, 30) ?? (isImage ? "screenshot" : "upload"),
            ContentType = type,
            DurationSeconds = isImage ? 0 : Math.Max(0, durationSeconds),
            Width = Math.Max(0, width), Height = Math.Max(0, height),
        };
        var ext = Extension(type, file.FileName);
        var raw = _svc.PathOf($"{r.Id}.upload{ext}");
        await using (var fs = System.IO.File.Create(raw)) await file.CopyToAsync(fs);

        var final = _svc.PathOf($"{r.Id}{ext}");
        // Browser recordings get a duration and seek index (stream copy, no re-encode).
        if (!isImage && ext == ".webm" && await _media.MakeSeekableAsync(raw, final)) System.IO.File.Delete(raw);
        else System.IO.File.Move(raw, final, overwrite: true);
        r.FileName = Path.GetFileName(final);
        r.SizeBytes = new FileInfo(final).Length;

        var probe = await _media.ProbeAsync(final);
        if (probe is not null)
        {
            if (!isImage && probe.Duration > 0) r.DurationSeconds = probe.Duration;
            if (probe.Width > 0) { r.Width = probe.Width; r.Height = probe.Height; }
        }
        if (!isImage && type.StartsWith("video/"))
        {
            var poster = _svc.PathOf($"{r.Id}.jpg");
            if (await _media.PosterAsync(final, poster, Math.Min(1.0, r.DurationSeconds / 3))) r.PosterFileName = Path.GetFileName(poster);
        }

        _db.Recordings.Add(r);
        await _db.SaveChangesAsync();
        return Ok(Dto(r, full: true));
    }

    public record PatchRequest(string? Title, string? Notes, double? TrimStart, double? TrimEnd, bool? ClearTrim);

    [HttpPatch("{id}")]
    public async Task<IActionResult> Patch(string id, [FromBody] PatchRequest body)
    {
        var r = await FindAsync(id);
        if (r is null) return NotFound(new { error = "That recording isn't here any more." });
        if (body.Title is not null) r.Title = Clean(body.Title, 200) ?? r.Title;
        if (body.Notes is not null) r.Notes = Clean(body.Notes, 4000);
        if (body.ClearTrim == true) { r.TrimStart = null; r.TrimEnd = null; }
        else if (body.TrimStart is not null || body.TrimEnd is not null)
        {
            var start = Math.Max(0, body.TrimStart ?? r.TrimStart ?? 0);
            var end = body.TrimEnd ?? r.TrimEnd ?? r.DurationSeconds;
            if (r.DurationSeconds > 0) end = Math.Min(end, r.DurationSeconds);
            if (end - start < 1) return BadRequest(new { error = "Keep at least one second of the recording." });
            r.TrimStart = start > 0.05 ? start : null;
            r.TrimEnd = r.DurationSeconds > 0 && end >= r.DurationSeconds - 0.05 ? null : end;
        }
        r.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return Ok(Dto(r, full: true));
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        var r = await FindAsync(id);
        if (r is null) return NoContent();
        foreach (var f in new[] { r.FileName, r.PosterFileName }.Where(f => !string.IsNullOrEmpty(f)))
            TryDelete(_svc.PathOf(f!));
        if (Directory.Exists(_svc.ExportsDir))
            foreach (var f in Directory.GetFiles(_svc.ExportsDir, $"{r.Id}*")) TryDelete(f);
        _db.Recordings.Remove(r);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // ── Media ───────────────────────────────────────────────────────────────
    [HttpGet("{id}/media")]
    [AllowAnonymous, SignedUrlAccess]
    public async Task<IActionResult> Media(string id, [FromQuery] long exp, [FromQuery] string? sig)
    {
        var r = await FindForLinkAsync(id, "media", exp, sig);
        if (r is null || !System.IO.File.Exists(_svc.PathOf(r.FileName))) return NotFound();
        return PhysicalFile(_svc.PathOf(r.FileName), InlineType(r.ContentType), enableRangeProcessing: true);
    }

    [HttpGet("{id}/poster")]
    [AllowAnonymous, SignedUrlAccess]
    public async Task<IActionResult> Poster(string id, [FromQuery] long exp, [FromQuery] string? sig)
    {
        var r = await FindForLinkAsync(id, "poster", exp, sig);
        if (r is null) return NotFound();
        if (r.Kind == "screenshot") return PhysicalFile(_svc.PathOf(r.FileName), InlineType(r.ContentType));
        if (string.IsNullOrEmpty(r.PosterFileName) || !System.IO.File.Exists(_svc.PathOf(r.PosterFileName))) return NotFound();
        return PhysicalFile(_svc.PathOf(r.PosterFileName), "image/jpeg");
    }

    [HttpGet("{id}/download")]
    [AllowAnonymous, SignedUrlAccess]
    public async Task<IActionResult> Download(string id, [FromQuery] long exp, [FromQuery] string? sig)
    {
        var r = await FindForLinkAsync(id, "download", exp, sig);
        if (r is null || !System.IO.File.Exists(_svc.PathOf(r.FileName))) return NotFound();
        return PhysicalFile(_svc.PathOf(r.FileName), r.ContentType, SafeName(r.Title) + Path.GetExtension(r.FileName), enableRangeProcessing: true);
    }

    [HttpPost("{id}/view")]
    public async Task<IActionResult> View(string id)
    {
        var r = await FindAsync(id);
        if (r is null) return NotFound();
        r.Views++;
        await _db.SaveChangesAsync();
        return Ok(new { views = r.Views });
    }

    // ── Transcript + AI ─────────────────────────────────────────────────────
    [HttpPost("{id}/transcribe")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Transcribe(string id)
    {
        var r = await FindAsync(id);
        if (r is null) return NotFound(new { error = "That recording isn't here any more." });
        if (r.Kind != "video") return BadRequest(new { error = "Pictures have no sound to transcribe." });

        var job = await _jobs.StartAsync(UserId, ModuleName, "recording:transcribe", $"Transcript: {r.Title}");
        r.TranscriptStatus = "working"; r.TranscriptError = null;
        await _db.SaveChangesAsync();
        try
        {
            var result = await _stt.TranscribeAsync(_svc.PathOf(r.FileName), HttpContext.RequestAborted);
            r.SegmentsJson = JsonSerializer.Serialize(result.Segments, RecordingService.Json);
            r.TranscriptEngine = result.Engine;
            r.TranscriptStatus = "ready";
            r.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            await _jobs.CompleteAsync(job, result.Segments.Count == 0 ? "No speech found" : $"{result.Segments.Count} lines");

            // The read-out follows straight away; a failure here leaves the transcript in place.
            if (result.Segments.Count > 0)
            {
                try { await ApplyInsightsAsync(r); }
                catch (Exception ex) { _logger.LogWarning(ex, "Insights after transcript failed"); }
            }
            return Ok(Dto(r, full: true));
        }
        catch (Exception ex)
        {
            r.TranscriptStatus = "failed";
            r.TranscriptError = ex is InvalidOperationException ? ex.Message : "The transcript couldn't be made. Try again.";
            await _db.SaveChangesAsync();
            await _jobs.FailAsync(job, ex.Message);
            _logger.LogWarning(ex, "Transcription failed for {Id}", id);
            return BadRequest(new { error = r.TranscriptError, recording = Dto(r, full: true) });
        }
    }

    [HttpPost("{id}/insights")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Insights(string id)
    {
        var r = await FindAsync(id);
        if (r is null) return NotFound(new { error = "That recording isn't here any more." });
        try { await ApplyInsightsAsync(r); return Ok(Dto(r, full: true)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Insights failed");
            return BadRequest(new { error = "The AI couldn't be reached. Check the AI service in Atrium's settings, then try again." });
        }
    }

    private async Task ApplyInsightsAsync(Recording r)
    {
        var insights = await _svc.InsightsAsync(r);
        // A recording still called "Recording 3 May, 10:12" takes the AI's title.
        var aiTitle = insights["title"]?.ToString();
        if (!string.IsNullOrWhiteSpace(aiTitle) && (r.Title.StartsWith("Recording ") || r.Title.StartsWith("Screen recording")))
            r.Title = aiTitle.Length > 200 ? aiTitle[..200] : aiTitle;
        r.InsightsJson = insights.ToJsonString();
        r.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    public record AskRequest(string? Question);

    [HttpPost("{id}/ask")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Ask(string id, [FromBody] AskRequest body)
    {
        var r = await FindAsync(id);
        if (r is null) return NotFound(new { error = "That recording isn't here any more." });
        var q = Clean(body?.Question, 1000);
        if (q is null) return BadRequest(new { error = "Type a question first." });
        try { return Ok(new { answer = await _svc.AskAsync(r, q) }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Ask failed");
            return BadRequest(new { error = "The AI couldn't be reached. Check the AI service in Atrium's settings, then try again." });
        }
    }

    /// <summary>Hands the transcript to Signal's eight analysis tools as a new session.</summary>
    [HttpPost("{id}/analyse")]
    public async Task<IActionResult> Analyse(string id)
    {
        var r = await FindAsync(id);
        if (r is null) return NotFound(new { error = "That recording isn't here any more." });
        var segs = RecordingService.Segments(r);
        if (segs.Count == 0) return BadRequest(new { error = "Make a transcript first." });
        var session = new InteractionSession
        {
            UserId = UserId,
            SourceLabel = r.Title,
            Transcript = SpeechTranscriber.ToPlainTranscript(segs),
            AnalysesJson = "{}",
        };
        _db.InteractionSessions.Add(session);
        await _db.SaveChangesAsync();
        return Ok(new { sessionId = session.Id });
    }

    // ── Comments ────────────────────────────────────────────────────────────
    public record CommentRequest(double At, string? Text);

    [HttpPost("{id}/comments")]
    public async Task<IActionResult> AddComment(string id, [FromBody] CommentRequest body)
    {
        var r = await FindAsync(id);
        if (r is null) return NotFound(new { error = "That recording isn't here any more." });
        var text = Clean(body?.Text, 2000);
        if (text is null) return BadRequest(new { error = "Write a comment first." });
        var list = JsonNode.Parse(string.IsNullOrWhiteSpace(r.CommentsJson) ? "[]" : r.CommentsJson) as JsonArray ?? new JsonArray();
        list.Add(new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString("N")[..12],
            ["at"] = Math.Max(0, body!.At),
            ["text"] = text,
            ["createdAt"] = DateTime.UtcNow.ToString("o"),
        });
        r.CommentsJson = new JsonArray(list.OrderBy(c => c?["at"]?.GetValue<double>() ?? 0).Select(c => c?.DeepClone()).ToArray()).ToJsonString();
        r.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return Ok(Dto(r, full: true));
    }

    [HttpDelete("{id}/comments/{commentId}")]
    public async Task<IActionResult> DeleteComment(string id, string commentId)
    {
        var r = await FindAsync(id);
        if (r is null) return NotFound(new { error = "That recording isn't here any more." });
        var list = JsonNode.Parse(string.IsNullOrWhiteSpace(r.CommentsJson) ? "[]" : r.CommentsJson) as JsonArray ?? new JsonArray();
        r.CommentsJson = new JsonArray(list.Where(c => c?["id"]?.ToString() != commentId).Select(c => c?.DeepClone()).ToArray()).ToJsonString();
        await _db.SaveChangesAsync();
        return Ok(Dto(r, full: true));
    }

    // ── Exports ─────────────────────────────────────────────────────────────
    /// <summary>Makes (or reuses) the MP4 for the current trim; the page then downloads it with GET.</summary>
    [HttpPost("{id}/export/mp4")]
    public async Task<IActionResult> PrepareMp4(string id)
    {
        var r = await FindAsync(id);
        if (r is null) return NotFound(new { error = "That recording isn't here any more." });
        if (r.Kind != "video") return BadRequest(new { error = "Only videos can be saved as MP4." });
        if (!_media.Available) return BadRequest(new { error = _stt.WhyUnavailable() });
        var path = await EnsureMp4Async(r);
        return path is null
            ? BadRequest(new { error = "The MP4 couldn't be made. The original file is still available to download." })
            : Ok(new { ready = true, sizeBytes = new FileInfo(path).Length });
    }

    [HttpGet("{id}/export/mp4")]
    [AllowAnonymous, SignedUrlAccess]
    public async Task<IActionResult> GetMp4(string id, [FromQuery] long exp, [FromQuery] string? sig)
    {
        var r = await FindForLinkAsync(id, "export/mp4", exp, sig);
        if (r is null) return NotFound();
        var path = Mp4Path(r);
        if (!System.IO.File.Exists(path)) path = await EnsureMp4Async(r);
        if (path is null) return NotFound();
        return PhysicalFile(path, "video/mp4", SafeName(r.Title) + ".mp4", enableRangeProcessing: true);
    }

    /// <summary>One HTML file with the video, summary, chapters, transcript and comments inside.</summary>
    [HttpGet("{id}/export/page")]
    [AllowAnonymous, SignedUrlAccess]
    public async Task<IActionResult> SharePage(string id, [FromQuery] long exp, [FromQuery] string? sig)
    {
        var r = await FindForLinkAsync(id, "export/page", exp, sig);
        if (r is null) return NotFound();
        string media = _svc.PathOf(r.FileName), type = r.ContentType;
        if (r.Kind == "video" && _media.Available && await EnsureMp4Async(r) is { } mp4) { media = mp4; type = "video/mp4"; }
        if (new FileInfo(media).Length > 300L * 1024 * 1024)
            return BadRequest(new { error = "This recording is too big for a single page (over 300 MB). Download the MP4 instead, or trim it." });
        Response.ContentType = "text/html; charset=utf-8";
        Response.Headers.ContentDisposition = $"attachment; filename=\"{SafeName(r.Title)}.html\"";
        await _svc.WriteSharePageAsync(r, media, type, Response.Body);
        return new EmptyResult();
    }

    private string Mp4Path(Recording r)
    {
        var key = $"{r.TrimStart?.ToString("0.##", CultureInfo.InvariantCulture) ?? "0"}-{r.TrimEnd?.ToString("0.##", CultureInfo.InvariantCulture) ?? "end"}";
        return Path.Combine(_svc.ExportsDir, $"{r.Id}-{key}.mp4");
    }

    private async Task<string?> EnsureMp4Async(Recording r)
    {
        var path = Mp4Path(r);
        if (System.IO.File.Exists(path)) return path;
        Directory.CreateDirectory(_svc.ExportsDir);
        foreach (var old in Directory.GetFiles(_svc.ExportsDir, $"{r.Id}-*.mp4")) TryDelete(old);
        var job = await _jobs.StartAsync(r.UserId, ModuleName, "recording:mp4", $"MP4: {r.Title}");
        var probe = await _media.ProbeAsync(_svc.PathOf(r.FileName));
        var tmp = path + ".part.mp4";
        var ok = await _media.ToMp4Async(_svc.PathOf(r.FileName), tmp, r.TrimStart, r.TrimEnd, probe?.HasAudio ?? true);
        if (!ok) { TryDelete(tmp); await _jobs.FailAsync(job, "ffmpeg could not convert it"); return null; }
        System.IO.File.Move(tmp, path, overwrite: true);
        await _jobs.CompleteAsync(job, $"{new FileInfo(path).Length / 1048576.0:0.#} MB");
        return path;
    }

    // ── Helpers ─────────────────────────────────────────────────────────────
    private object Dto(Recording r, bool full) => new
    {
        id = r.Id,
        title = r.Title,
        notes = r.Notes,
        kind = r.Kind,
        source = r.Source,
        contentType = r.ContentType,
        sizeBytes = r.SizeBytes,
        durationSeconds = r.DurationSeconds,
        width = r.Width,
        height = r.Height,
        hasPoster = r.Kind == "screenshot" || !string.IsNullOrEmpty(r.PosterFileName),
        trimStart = r.TrimStart,
        trimEnd = r.TrimEnd,
        transcriptStatus = r.TranscriptStatus,
        transcriptError = r.TranscriptError,
        transcriptEngine = r.TranscriptEngine,
        segments = full ? RecordingService.Segments(r) : null,
        insights = RecordingService.ParseObject(r.InsightsJson) ?? new JsonObject(),
        comments = full ? JsonNode.Parse(string.IsNullOrWhiteSpace(r.CommentsJson) ? "[]" : r.CommentsJson) : null,
        commentCount = (JsonNode.Parse(string.IsNullOrWhiteSpace(r.CommentsJson) ? "[]" : r.CommentsJson) as JsonArray)?.Count ?? 0,
        views = r.Views,
        urls = new Dictionary<string, string>
        {
            ["media"] = Link(r, "media"), ["poster"] = Link(r, "poster"), ["download"] = Link(r, "download"),
            ["export/mp4"] = Link(r, "export/mp4"), ["export/page"] = Link(r, "export/page"),
        },
        createdAt = DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc),
        updatedAt = DateTime.SpecifyKind(r.UpdatedAt, DateTimeKind.Utc),
    };

    private static string? Clean(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        return s.Length > max ? s[..max] : s;
    }

    private static string Extension(string type, string? name)
    {
        if (type.Contains("webm")) return ".webm";
        if (type.Contains("mp4")) return ".mp4";
        if (type.Contains("quicktime")) return ".mov";
        if (type.Contains("png")) return ".png";
        if (type.Contains("jpeg") || type.Contains("jpg")) return ".jpg";
        if (type.Contains("gif")) return ".gif";
        if (type.Contains("webp")) return ".webp";
        if (type.Contains("mpeg") && type.StartsWith("audio")) return ".mp3";
        if (type.Contains("wav")) return ".wav";
        var ext = Path.GetExtension(name ?? "").ToLowerInvariant();
        return ext is { Length: > 1 and <= 6 } && ext.All(c => c == '.' || char.IsLetterOrDigit(c)) ? ext : ".bin";
    }

    private static string SafeName(string title)
    {
        var name = new string(title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(name) ? "recording" : (name.Length > 80 ? name[..80] : name);
    }

    private static void TryDelete(string path) { try { System.IO.File.Delete(path); } catch { /* best effort */ } }
}
