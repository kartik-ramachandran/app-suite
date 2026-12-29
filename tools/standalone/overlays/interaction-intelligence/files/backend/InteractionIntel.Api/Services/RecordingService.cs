using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using InteractionIntel.Api.Models;

namespace InteractionIntel.Api.Services;

/// <summary>
/// The recordings library behind Signal's recorder: where files live, the AI
/// read-out of a recording (title, summary, chapters, action items), questions
/// about it, and the self-contained share page.
/// </summary>
public class RecordingService
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IAIService _ai;
    private readonly ILogger<RecordingService> _logger;

    public string Root { get; }
    public string ExportsDir => Path.Combine(Root, "exports");

    public RecordingService(IAIService ai, IConfiguration config, IWebHostEnvironment env, ILogger<RecordingService> logger)
    {
        _ai = ai;
        _logger = logger;
        // Next to the app's database when Atrium runs it (APP_DATA_DIR), else beside the app.
        var dataDir = Environment.GetEnvironmentVariable("APP_DATA_DIR");
        Root = Path.Combine(string.IsNullOrWhiteSpace(dataDir) ? Path.Combine(env.ContentRootPath, "data") : dataDir, "recordings");
        Directory.CreateDirectory(Root);
    }

    public string PathOf(string fileName) => Path.Combine(Root, Path.GetFileName(fileName));

    public static List<SpeechSegment> Segments(Recording r) =>
        JsonSerializer.Deserialize<List<SpeechSegment>>(string.IsNullOrWhiteSpace(r.SegmentsJson) ? "[]" : r.SegmentsJson, Json) ?? new();

    public static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>"[m:ss] text" lines, merged into ~20-second lines, capped for the model's context.</summary>
    public static string TimedTranscript(List<SpeechSegment> segs, int maxChars = 60000)
    {
        var sb = new StringBuilder();
        double lineStart = -1; var line = new StringBuilder();
        void Flush() { if (line.Length > 0) sb.Append('[').Append(Clock(lineStart)).Append("] ").Append(line.ToString().Trim()).Append('\n'); line.Clear(); }
        foreach (var s in segs)
        {
            if (lineStart < 0 || s.Start - lineStart > 20) { Flush(); lineStart = s.Start; }
            line.Append(s.Text).Append(' ');
        }
        Flush();
        var text = sb.ToString();
        return text.Length > maxChars ? text[..maxChars] + "\n[…transcript shortened…]" : text;
    }

    // ── AI read-out ─────────────────────────────────────────────────────────
    public async Task<JsonObject> InsightsAsync(Recording r)
    {
        var segs = Segments(r);
        if (segs.Count == 0) throw new InvalidOperationException("Make a transcript first — the summary and chapters are written from it.");
        var instruction =
            "You turn the transcript of a screen recording or video message into the read-out a viewer sees beside the video. " +
            "Timestamps are in [m:ss]. Write plainly and specifically, using the names, products, numbers and steps actually said. " +
            "Never invent anything that isn't in the transcript.\n\n" +
            "Return ONLY a minified JSON object with exactly these keys:\n" +
            "{\"title\": a specific title of at most 70 characters (not 'Screen recording'),\n" +
            " \"summary\": 2-4 sentences on what the video covers and why it matters,\n" +
            " \"chapters\": [{\"at\": seconds as a number, \"title\": at most 6 words}] — 2 to 10 chapters in order, the first at 0, each starting where its topic starts,\n" +
            " \"actionItems\": [string] — concrete next steps or requests made in the video, with the owner when said; [] if none,\n" +
            " \"keyMoments\": [{\"at\": seconds, \"label\": short label}] — up to 6 moments worth jumping to (a decision, a bug shown, a number),\n" +
            " \"tags\": [string] — up to 5 one- or two-word topics}.\n" +
            "No markdown fences, no commentary.";
        var res = await _ai.TestPromptAsync(new PromptTestRequest
        {
            PromptContent = instruction,
            UserInput = $"Video length: {Clock(r.DurationSeconds)}\nCurrent title: {r.Title}\n\nTRANSCRIPT\n{TimedTranscript(segs)}",
        });
        var obj = ParseObject(res.Result) ?? throw new InvalidOperationException("The AI's answer couldn't be read. Try again.");
        var max = r.DurationSeconds > 0 ? r.DurationSeconds : segs[^1].End;
        foreach (var key in new[] { "chapters", "keyMoments" })
            if (obj[key] is JsonArray arr)
                foreach (var item in arr.OfType<JsonObject>())
                    if (item["at"] is JsonValue v && v.TryGetValue<double>(out var at)) item["at"] = Math.Clamp(at, 0, max);
        return obj;
    }

    public async Task<string> AskAsync(Recording r, string question)
    {
        var segs = Segments(r);
        if (segs.Count == 0) throw new InvalidOperationException("Make a transcript first — answers come from what is said in the video.");
        var res = await _ai.TestPromptAsync(new PromptTestRequest
        {
            PromptContent =
                "Answer the viewer's question about a video using ONLY its transcript (timestamps in [m:ss]). " +
                "Be direct and brief (at most 5 sentences or a short list). After each fact, cite the moment as [m:ss] " +
                "exactly as it appears in the transcript so the viewer can jump there. If the video doesn't say, reply that it isn't covered.",
            UserInput = $"QUESTION: {question.Trim()}\n\nTRANSCRIPT\n{TimedTranscript(segs)}",
        });
        return res.Result.Trim();
    }

    public static JsonObject? ParseObject(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var a = text.IndexOf('{'); var b = text.LastIndexOf('}');
        if (a < 0 || b <= a) return null;
        try { return JsonNode.Parse(text[a..(b + 1)]) as JsonObject; } catch { return null; }
    }

    // ── Share page ──────────────────────────────────────────────────────────
    /// <summary>
    /// One HTML file holding the video, chapters, summary, transcript and
    /// comments: open it in any browser, attach it to an email or drop it in a
    /// shared folder. Nothing is uploaded anywhere.
    /// </summary>
    public async Task WriteSharePageAsync(Recording r, string mediaPath, string mediaType, Stream output)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var insights = ParseObject(r.InsightsJson) ?? new JsonObject();
        var segs = Segments(r);
        var comments = JsonNode.Parse(string.IsNullOrWhiteSpace(r.CommentsJson) ? "[]" : r.CommentsJson) as JsonArray ?? new JsonArray();
        var start = r.TrimStart ?? 0;

        var head = new StringBuilder();
        head.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
            .Append("<title>").Append(E(r.Title)).Append("</title><style>")
            .Append(":root{--ink:#1d2736;--muted:#5b6575;--line:#e3e7ec;--brand:#126f78;--soft:#ecf8f8}*{box-sizing:border-box}")
            .Append("body{margin:0;font:15px/1.55 'Segoe UI',system-ui,sans-serif;color:var(--ink);background:#f6f8fa}")
            .Append(".wrap{max-width:1180px;margin:0 auto;padding:28px 20px 48px;display:grid;grid-template-columns:minmax(0,1fr) 340px;gap:24px}")
            .Append("@media(max-width:900px){.wrap{grid-template-columns:1fr}}h1{margin:0 0 4px;font-size:24px}.meta{color:var(--muted);font-size:13px;margin-bottom:14px}")
            .Append("video,img.shot{width:100%;border-radius:12px;background:#000;display:block}.card{background:#fff;border:1px solid var(--line);border-radius:12px;padding:16px 18px;margin-top:16px}")
            .Append("h2{font-size:13px;text-transform:uppercase;letter-spacing:.08em;color:var(--muted);margin:0 0 10px}")
            .Append("button.t{border:0;background:var(--soft);color:var(--brand);font:600 12px/1 inherit;padding:5px 7px;border-radius:6px;cursor:pointer;margin-right:8px;flex:none}")
            .Append(".row{display:flex;align-items:baseline;padding:5px 0}.seg{display:flex;gap:4px;padding:5px 6px;border-radius:8px}.seg.on{background:var(--soft)}")
            .Append(".side{max-height:calc(100vh - 56px);overflow:auto;position:sticky;top:28px}ul{margin:0;padding-left:18px}.foot{color:var(--muted);font-size:12px;margin-top:22px}")
            .Append("</style></head><body><div class=\"wrap\"><main><h1>").Append(E(r.Title)).Append("</h1><div class=\"meta\">")
            .Append(E(r.CreatedAt.ToLocalTime().ToString("d MMMM yyyy", CultureInfo.InvariantCulture)));
        if (r.Kind == "video") head.Append(" · ").Append(Clock(((r.TrimEnd ?? r.DurationSeconds) - start)));
        head.Append("</div>");
        await WriteAsync(output, head.ToString());

        // The media itself, inline as base64 so the page is one self-contained file.
        await WriteAsync(output, r.Kind == "video"
            ? $"<video id=\"v\" controls playsinline preload=\"metadata\" src=\"data:{mediaType};base64,"
            : $"<img class=\"shot\" alt=\"{E(r.Title)}\" src=\"data:{mediaType};base64,");
        await using (var media = File.OpenRead(mediaPath))
        {
            var buffer = new byte[3 * 1024 * 1024]; // multiple of 3: base64 chunks join without padding
            int n;
            while ((n = await ReadFullAsync(media, buffer)) > 0)
                await WriteAsync(output, Convert.ToBase64String(buffer, 0, n));
        }
        await WriteAsync(output, r.Kind == "video" ? "\"></video>" : "\">");

        var body = new StringBuilder();
        var summary = insights["summary"]?.ToString();
        if (!string.IsNullOrWhiteSpace(r.Notes) || !string.IsNullOrWhiteSpace(summary))
            body.Append("<div class=\"card\"><h2>Summary</h2><p style=\"margin:0\">").Append(E(summary ?? r.Notes)).Append("</p>")
                .Append(!string.IsNullOrWhiteSpace(summary) && !string.IsNullOrWhiteSpace(r.Notes) ? $"<p style=\"margin:10px 0 0;color:var(--muted)\">{E(r.Notes)}</p>" : "")
                .Append("</div>");
        if (insights["actionItems"] is JsonArray actions && actions.Count > 0)
        {
            body.Append("<div class=\"card\"><h2>Action items</h2><ul>");
            foreach (var a in actions) body.Append("<li>").Append(E(a?.ToString())).Append("</li>");
            body.Append("</ul></div>");
        }
        if (comments.Count > 0)
        {
            body.Append("<div class=\"card\"><h2>Comments</h2>");
            foreach (var c in comments.OfType<JsonObject>())
            {
                var at = c["at"]?.GetValue<double>() ?? 0;
                body.Append("<div class=\"row\">").Append(TimeButton(at, start)).Append(E(c["text"]?.ToString())).Append("</div>");
            }
            body.Append("</div>");
        }
        body.Append("<div class=\"foot\">Made with Signal in Atrium. This page holds the whole recording — nothing was uploaded anywhere.</div></main><aside class=\"side\">");
        if (r.Kind == "video" && insights["chapters"] is JsonArray chapters && chapters.Count > 0)
        {
            body.Append("<div class=\"card\" style=\"margin-top:0\"><h2>Chapters</h2>");
            foreach (var ch in chapters.OfType<JsonObject>())
                body.Append("<div class=\"row\">").Append(TimeButton(ch["at"]?.GetValue<double>() ?? 0, start)).Append(E(ch["title"]?.ToString())).Append("</div>");
            body.Append("</div>");
        }
        if (segs.Count > 0)
        {
            body.Append("<div class=\"card\"><h2>Transcript</h2>");
            foreach (var s in segs.Where(s => r.TrimEnd is null || s.Start < r.TrimEnd).Where(s => s.End >= start))
                body.Append("<div class=\"seg\" data-s=\"").Append((s.Start - start).ToString("0.##", CultureInfo.InvariantCulture))
                    .Append("\">").Append(TimeButton(s.Start, start)).Append("<span>").Append(E(s.Text)).Append("</span></div>");
            body.Append("</div>");
        }
        body.Append("</aside></div><script>")
            .Append("var v=document.getElementById('v');document.addEventListener('click',function(e){var b=e.target.closest('button.t');if(b&&v){v.currentTime=+b.dataset.t;v.play()}});")
            .Append("var segs=[].slice.call(document.querySelectorAll('.seg'));if(v)v.addEventListener('timeupdate',function(){var t=v.currentTime,cur=null;segs.forEach(function(s){if(+s.dataset.s<=t)cur=s});segs.forEach(function(s){s.classList.toggle('on',s===cur)})});")
            .Append("</script></body></html>");
        await WriteAsync(output, body.ToString());

        static string TimeButton(double at, double start) =>
            $"<button class=\"t\" data-t=\"{Math.Max(0, at - start).ToString("0.##", CultureInfo.InvariantCulture)}\">{Clock(Math.Max(0, at - start))}</button>";
    }

    private static async Task<int> ReadFullAsync(Stream s, byte[] buffer)
    {
        int total = 0, n;
        while (total < buffer.Length && (n = await s.ReadAsync(buffer.AsMemory(total, buffer.Length - total))) > 0) total += n;
        return total;
    }

    private static Task WriteAsync(Stream s, string text) => s.WriteAsync(Encoding.UTF8.GetBytes(text)).AsTask();
}
