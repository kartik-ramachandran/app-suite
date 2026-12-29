using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Research.Api.Data;
using Research.Api.Data.Repositories;
using Research.Api.Services;

namespace Research.Api.Controllers;

/// <summary>
/// Study Studio: turn a topic (or the user's own notes/report text) into one of
/// 20 student-friendly learning formats — study notes, sticky boards, mind maps,
/// flashcards, quizzes, and more. The model returns structured JSON per renderer
/// archetype; the frontend does all the visuals.
/// </summary>
[Authorize]
[ApiController]
[Route("api/study")]
public class StudyController : ControllerBase
{
    private readonly PromptDbContext _db;   // ReaderBooks (an EF entity) for the book import
    private readonly StudyRepository _study;
    private readonly StudyDesigner _designer;
    private readonly JobLogService _jobLog;
    private readonly KnowledgeWeaverService _weaver;
    private readonly BookStorageService _books;
    private readonly ILogger<StudyController> _logger;

    public StudyController(PromptDbContext db, StudyRepository study, StudyDesigner designer, JobLogService jobLog,
        KnowledgeWeaverService weaver, BookStorageService books, ILogger<StudyController> logger)
    {
        _db = db;
        _study = study;
        _designer = designer;
        _jobLog = jobLog;
        _weaver = weaver;
        _books = books;
        _logger = logger;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    private const int MaxContentChars = 60_000;

    private static string? Clip(string? text, int max)
    {
        var t = text?.Trim();
        return t != null && t.Length > max ? t[..max] : t;
    }

    // ── Catalog ──────────────────────────────────────────────────────────────

    [HttpGet("styles")]
    public IActionResult Styles() =>
        Ok(StudyStyleCatalog.All.Select(s => new { id = s.Id, label = s.Label, group = s.Group, icon = s.Icon, archetype = s.Archetype, blurb = s.Blurb }));

    // ── Generation ───────────────────────────────────────────────────────────

    [HttpPost("generate")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Generate([FromBody] StudyGenerateRequest req)
    {
        var style = StudyStyleCatalog.Find(req?.StyleId);
        if (style == null) return BadRequest(new { error = "Pick a valid style." });

        var topic = req!.Topic?.Trim();
        var content = Clip(req.Content, MaxContentChars);
        if (string.IsNullOrEmpty(topic) && string.IsNullOrEmpty(content))
            return BadRequest(new { error = "Give a topic to learn, or paste your own material." });
        if (!_designer.IsAvailable) return StatusCode(503, new { error = "AI generation is not available right now." });

        var job = await _jobLog.StartAsync(UserId, "study", style.Id, $"{style.Label}: {topic ?? StudyDesigner.Truncate(content!, 60)}");
        try
        {
            // Not tied to the request: the document is saved to history and the job log
            // notifies when it is ready, so leaving the page mustn't lose it.
            var doc = await _designer.GenerateAsync(style, req, topic, content, CancellationToken.None);
            if (doc == null)
            {
                await _jobLog.FailAsync(job, "The result did not parse — please try again.");
                return StatusCode(502, new { error = "The AI returned an unusable result — please try again." });
            }

            var id = await _study.AddDocAsync(UserId, style.Id, topic, doc.Title, doc.Json);
            await _weaver.CaptureAsync(UserId, doc.Title, doc.Json, "study", "created", $"study-doc:{id}");
            await _jobLog.CompleteAsync(job, doc.Title);
            return Ok(new { id, styleId = style.Id, title = doc.Title, data = JsonSerializer.Deserialize<JsonElement>(doc.Json) });
        }
        catch (Exception ex)
        {
            await _jobLog.FailAsync(job, ex.Message);
            _logger.LogError(ex, "Study generation failed for style {Style}", style.Id);
            return StatusCode(502, new { error = "Generation failed — please try again." });
        }
    }

    // ── Import from an uploaded book (Book Reader hand-off) ──────────────────

    /// <summary>
    /// Turns an already-uploaded study/exam guide into study documents.
    ///
    /// The mirror of Recipes.ImportFromBook: opt-in behind the Book Reader's
    /// offer banner, and the book is marked imported so accepting twice cannot
    /// double the library. Each chapter-sized topic becomes its own StudyDoc
    /// in the "notes" archetype — the shape every Study Studio surface
    /// (viewer, reviews, decks) already renders.
    ///
    /// ?mode=cram upgrades the import to a study pack: per topic, one further
    /// AI pass adds flashcards (cards), a practice quiz (worksheet) and — when
    /// the topic is structural — a mermaid diagram. Cards land in the SM-2
    /// review flow automatically because reviews hang off StudyDocs by id.
    /// A topic whose cram pass fails still keeps its notes; cram never turns
    /// a working import into a failed one.
    /// </summary>
    [HttpPost("import-from-book/{bookId:guid}")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> ImportFromBook(Guid bookId, [FromQuery] string? mode, CancellationToken ct)
    {
        var book = await _db.ReaderBooks
            .FirstOrDefaultAsync(b => b.Id == bookId && b.UserId == UserId && b.DeletedAt == null, ct);

        if (book is null) return NotFound(new { error = "Book not found." });
        if (book.Status != "ready")
            return BadRequest(new { error = "This book is still being prepared." });
        if (book.ImportedAt is not null)
            return Conflict(new
            {
                error = $"Already imported {book.ImportedCount} study topics from this book.",
                importedCount = book.ImportedCount,
            });

        var text = await _books.ReadTextAsync($"{bookId}/text.txt", ct);
        if (string.IsNullOrWhiteSpace(text))
            return BadRequest(new { error = "The text for this book is no longer available." });
        if (!_designer.IsAvailable) return StatusCode(503, new { error = "AI generation is not available right now." });

        // One pass over the whole book. 60k chars covers a typical exam guide's
        // teaching content; beyond that the tail is appendices and answer keys.
        if (text.Length > MaxContentChars) text = text[..MaxContentChars];

        var job = await _jobLog.StartAsync(UserId, "study", "book-import", $"Study import: {book.Title}");
        try
        {
            var topics = await _designer.TopicsFromBookAsync(text, ct);
            if (topics.Count == 0)
            {
                await _jobLog.FailAsync(job, "No study topics could be read from this book.");
                return Ok(new { imported = 0, message = "No usable study topics could be found in this book." });
            }

            // Skip titles the user already has — importing the guide's second
            // edition must not double the library. Same contract as recipes.
            var existing = await _study.GetTitlesAsync(UserId, ct);
            var titles = new List<string>();
            var cram = string.Equals(mode, "cram", StringComparison.OrdinalIgnoreCase);
            var cramDocs = 0;
            foreach (var topic in topics)
            {
                if (existing.Contains(topic.Title)) continue;
                await _study.AddDocAsync(UserId, "notebook", book.Title, topic.Title, topic.Json, ct);
                titles.Add(topic.Title);

                // The cram pack: flashcards + quiz (+ diagram) per topic. Each
                // failure is logged and skipped — the notes doc above already
                // landed, and a pack missing one quiz beats an import that
                // rolled back five topics.
                if (!cram) continue;
                foreach (var item in await _designer.BuildCramPackAsync(topic.Title, topic.Json, ct))
                {
                    if (existing.Contains(item.Title)) continue;
                    await _study.AddDocAsync(UserId, item.StyleId, book.Title, item.Title, item.Json, ct);
                    cramDocs++;
                }
            }

            book.ImportedCount = titles.Count;
            book.ImportedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);

            await _jobLog.CompleteAsync(job, $"{titles.Count} topics from {book.Title}");
            _logger.LogInformation("Imported {Added} study topics from book {BookId} ({Skipped} already present)",
                titles.Count, bookId, topics.Count - titles.Count);

            return Ok(new
            {
                imported = titles.Count,
                skipped = topics.Count - titles.Count,
                cramDocs,
                titles = titles.Take(8),
            });
        }
        catch (Exception ex)
        {
            await _jobLog.FailAsync(job, ex.Message);
            _logger.LogError(ex, "Study import failed for book {BookId}", bookId);
            return StatusCode(502, new { error = "The import failed — please try again." });
        }
    }

    // ── Inkling: research + write the source document ────────────────────────

    /// <summary>
    /// Research a topic (live web) and write a substantive Markdown explainer —
    /// the document Inkling users then select passages from to embed visuals.
    /// </summary>
    [HttpPost("compose")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Compose([FromBody] StudyComposeRequest req, CancellationToken ct)
    {
        var topic = Clip(req?.Topic, 300);
        if (string.IsNullOrEmpty(topic)) return BadRequest(new { error = "Give a topic to research." });
        if (!_designer.IsAvailable) return StatusCode(503, new { error = "AI is not available right now." });

        var job = await _jobLog.StartAsync(UserId, "study", "compose", $"Inkling research: {topic}");
        try
        {
            var article = await _designer.ComposeAsync(req!, topic, ct);
            if (article == null)
            {
                await _jobLog.FailAsync(job, "Unusable result");
                return StatusCode(502, new { error = "The research came back unusable — please try again." });
            }
            await _jobLog.CompleteAsync(job, article.Title);
            return Ok(new { title = article.Title, markdown = article.Markdown });
        }
        catch (Exception ex)
        {
            await _jobLog.FailAsync(job, ex.Message);
            _logger.LogError(ex, "Inkling compose failed for topic {Topic}", topic);
            return StatusCode(502, new { error = "Research failed — please try again." });
        }
    }

    // ── Inkling: build a deck ────────────────────────────────────────────────

    /// <summary>
    /// Turn the same prompt Inkling researches a document from into a deck.
    ///
    /// The slides come back as text, deliberately. Every slide also carries a
    /// nominated visual -- what a diagram of this slide would show, and which
    /// style would suit it -- so swapping a slide's bullets for a drawn visual
    /// is one click and reuses exactly the same generator the inline visuals
    /// use. A deck where every slide is a picture is as unreadable as one where
    /// none is, so the model nominates visuals rather than insisting on them.
    /// </summary>
    [HttpPost("deck")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> Deck([FromBody] StudyDeckRequest req, CancellationToken ct)
    {
        var topic = Clip(req?.Topic, 300);
        var content = Clip(req?.Content, MaxContentChars);
        if (string.IsNullOrEmpty(topic) && string.IsNullOrEmpty(content))
            return BadRequest(new { error = "Give a topic to present, or paste your own material." });
        if (!_designer.IsAvailable) return StatusCode(503, new { error = "AI is not available right now." });

        var job = await _jobLog.StartAsync(UserId, "study", "deck", $"Inkling deck: {topic ?? StudyDesigner.Truncate(content!, 60)}");
        try
        {
            var deck = await _designer.DeckAsync(req!, topic, content, ct);
            if (deck == null)
            {
                await _jobLog.FailAsync(job, "The deck did not parse — please try again.");
                return StatusCode(502, new { error = "The deck came back unusable — please try again." });
            }
            if (deck.Slides.Count == 0)
            {
                await _jobLog.FailAsync(job, "No usable slides");
                return StatusCode(502, new { error = "The deck came back empty — please try again." });
            }

            await _jobLog.CompleteAsync(job, deck.Title);
            return Ok(new { title = deck.Title, subtitle = deck.Subtitle, slides = deck.Slides });
        }
        catch (Exception ex)
        {
            await _jobLog.FailAsync(job, ex.Message);
            _logger.LogError(ex, "Inkling deck failed for {Topic}", topic);
            return StatusCode(502, new { error = "Building the deck failed — please try again." });
        }
    }

    // ── Inkling saved documents (article + embedded visuals, max 100/user) ───

    [HttpPost("inkling-docs")]
    public async Task<IActionResult> SaveInklingDoc([FromBody] SaveInklingRequest req)
    {
        var content = req?.Content;
        if (string.IsNullOrWhiteSpace(content)) return BadRequest(new { error = "Nothing to save." });
        if (content.Length > 2_000_000) return BadRequest(new { error = "This document is too large to save." });
        if (!IsJson(content)) return BadRequest(new { error = "Invalid document payload." });

        var title = Clip(req!.Title, 200);
        if (string.IsNullOrEmpty(title)) title = "Untitled document";

        var savedAt = DateTime.UtcNow.ToString("o");
        var id = await _study.SaveInklingAsync(UserId, req.Id, title, content, savedAt);
        await _weaver.CaptureAsync(UserId, title, content, "inkling", "created", $"inkling-doc:{id}");
        return Ok(new { id, savedAt });
    }

    [HttpGet("inkling-docs")]
    public async Task<IActionResult> InklingDocs() => Ok(await _study.GetInklingsAsync(UserId));

    [HttpGet("inkling-docs/{id:int}")]
    public async Task<IActionResult> InklingDoc(int id)
    {
        var row = await _study.GetInklingAsync(UserId, id);
        if (row == null) return NotFound(new { error = "Not found." });
        return Ok(new { id = row.Id, title = row.Title, updatedAt = row.UpdatedAt, content = JsonSerializer.Deserialize<JsonElement>(row.ContentJson) });
    }

    [HttpDelete("inkling-docs/{id:int}")]
    public async Task<IActionResult> DeleteInklingDoc(int id)
    {
        await _study.DeleteInklingAsync(UserId, id);
        return NoContent();
    }

    // ── Goal suggestions (CreatePrompt-style picker) ─────────────────────────

    /// <summary>
    /// Suggest ~12 goal options for what the visual/study artifact should achieve,
    /// grounded in the topic or pasted text — same UX as the prompt builder's
    /// goal picker. Pass already-shown goals in `existing` for a fresh batch.
    /// </summary>
    [HttpPost("suggest-goals")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> SuggestGoals([FromBody] SuggestGoalsRequest req, CancellationToken ct)
    {
        var source = Clip(string.IsNullOrWhiteSpace(req?.Content) ? req?.Topic : req!.Content, 5000);
        if (string.IsNullOrEmpty(source)) return BadRequest(new { error = "Give a topic or some text first." });
        if (!_designer.IsAvailable) return StatusCode(503, new { error = "AI is not available right now." });

        return Ok(new { goals = await _designer.SuggestGoalsAsync(source, (req!.Existing ?? new List<string>()).Take(40).ToList(), ct) });
    }

    // ── Napkin-style visual suggestions ──────────────────────────────────────

    /// <summary>
    /// Given a selected piece of text, rank the 6 visual formats that would
    /// represent it best (the "✨ Visualize" flow available across modules).
    /// </summary>
    [HttpPost("suggest-visuals")]
    [EnableRateLimiting("ai-generation")]
    public async Task<IActionResult> SuggestVisuals([FromBody] SuggestVisualsRequest req, CancellationToken ct)
    {
        var text = Clip(req?.Text, 6000);
        if (string.IsNullOrEmpty(text)) return BadRequest(new { error = "Select some text first." });
        if (!_designer.IsAvailable) return StatusCode(503, new { error = "AI is not available right now." });

        return Ok(new { suggestions = await _designer.SuggestVisualsAsync(text, ct) });
    }

    // ── History ──────────────────────────────────────────────────────────────

    [HttpGet("docs")]
    public async Task<IActionResult> Docs() => Ok(await _study.GetDocsAsync(UserId));

    [HttpGet("docs/{id:int}")]
    public async Task<IActionResult> Doc(int id)
    {
        var row = await _study.GetDocAsync(UserId, id);
        if (row == null) return NotFound(new { error = "Not found." });
        return Ok(new { id = row.Id, styleId = row.StyleId, topic = row.Topic, title = row.Title, createdAt = row.CreatedAt, data = JsonSerializer.Deserialize<JsonElement>(row.DataJson) });
    }

    [HttpDelete("docs/{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        await _study.DeleteDocAsync(UserId, id);
        return NoContent();
    }

    // ── Spaced-repetition review state (SM-2 lite; one row per user+doc) ─────

    /// <summary>All review states for the user, joined with the doc's title/style
    /// so the frontend can render a "due for review" strip without extra fetches.</summary>
    [HttpGet("reviews")]
    public async Task<IActionResult> Reviews()
    {
        var rows = await _study.GetReviewsAsync(UserId);
        return Ok(rows.Select(r => new
        {
            docId = r.DocId,
            dueAt = r.DueAt,
            title = r.Title,
            styleId = r.StyleId,
            state = IsJson(r.StateJson) ? JsonSerializer.Deserialize<JsonElement>(r.StateJson) : (JsonElement?)null,
        }));
    }

    [HttpPut("reviews/{docId:int}")]
    public async Task<IActionResult> SaveReview(int docId, [FromBody] SaveReviewRequest req)
    {
        var state = req?.StateJson;
        if (string.IsNullOrWhiteSpace(state)) return BadRequest(new { error = "Nothing to save." });
        if (state.Length > 200_000) return BadRequest(new { error = "Review state too large." });
        if (!IsJson(state)) return BadRequest(new { error = "Invalid review state." });

        var savedAt = DateTime.UtcNow.ToString("o");
        var dueAt = req!.DueAt is { Length: > 0 and <= 40 } d ? d : null;
        return await _study.SaveReviewAsync(UserId, docId, state, dueAt, savedAt)
            ? Ok(new { docId, savedAt })
            : NotFound(new { error = "Not found." });
    }

    private static bool IsJson(string text)
    {
        try { using var _ = JsonDocument.Parse(text); return true; }
        catch (JsonException) { return false; }
    }
}
