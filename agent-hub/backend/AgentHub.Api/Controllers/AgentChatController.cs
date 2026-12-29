using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using AgentHub.Api.Data;
using AgentHub.Api.Models;
using AgentHub.Api.Services;
using AgentHub.Api.Services.Chat;
using System.Text;
using System.Text.Json;

namespace AgentHub.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/agentchat")]
public class AgentChatController : ControllerBase
{
    private const string HiddenContextStart = "\n\n<!-- agent-chat-context:start -->\n";
    private const string HiddenContextEnd = "\n<!-- agent-chat-context:end -->";

    private readonly PromptDbContext _db;
    private readonly ILogger<AgentChatController> _logger;
    private readonly IAIProviderFactory _providers;
    private readonly AttachmentExtractor _attachments;
    private readonly ChatCommandHandler _commands;
    private readonly ChatContextBuilder _context;

    public AgentChatController(
        PromptDbContext db,
        ILogger<AgentChatController> logger,
        IAIProviderFactory providers,
        AttachmentExtractor attachments,
        ChatCommandHandler commands,
        ChatContextBuilder context)
    {
        _db = db;
        _logger = logger;
        _providers = providers;
        _attachments = attachments;
        _commands = commands;
        _context = context;
    }

    // ── Sessions ──────────────────────────────────────────────────────────────

    [HttpGet("sessions")]
    public async Task<IActionResult> GetSessions([FromQuery] string? botType = null)
    {
        var userId = GetUserId();
        var query = _db.AgentChatSessions.Where(s => s.UserId == userId);
        if (!string.IsNullOrWhiteSpace(botType))
            // Include this bot's chats plus legacy untagged sessions (created before
            // sessions were tagged by bot) so older conversations aren't lost.
            query = query.Where(s => s.BotType == botType || s.BotType == null);

        var sessions = await query
            .OrderByDescending(s => s.UpdatedAt)
            .Take(100)
            .Select(s => new
            {
                s.SessionId, s.Title, s.BotType, s.UpdatedAt,
                messageCount = _db.AgentChatMessages.Count(m => m.SessionId == s.SessionId)
            })
            .ToListAsync();
        return Ok(sessions);
    }

    [HttpGet("sessions/{sessionId}/messages")]
    public async Task<IActionResult> GetMessages(string sessionId)
    {
        var userId = GetUserId();
        var session = await _db.AgentChatSessions.FirstOrDefaultAsync(s => s.SessionId == sessionId && s.UserId == userId);
        if (session == null) return NotFound();

        var rawMessages = await _db.AgentChatMessages
            .Where(m => m.SessionId == sessionId)
            .OrderBy(m => m.Id)
            .Select(m => new { m.Id, m.Role, m.Content, m.CreatedAt })
            .ToListAsync();

        var messages = rawMessages
            .Select(m => new { m.Id, m.Role, Content = StripHiddenContext(m.Content), m.CreatedAt })
            .ToList();

        return Ok(new { session = new { session.SessionId, session.Title }, messages });
    }

    [HttpDelete("sessions/{sessionId}")]
    public async Task<IActionResult> DeleteSession(string sessionId)
    {
        var userId = GetUserId();
        var session = await _db.AgentChatSessions.FirstOrDefaultAsync(s => s.SessionId == sessionId && s.UserId == userId);
        if (session == null) return NotFound();
        _db.AgentChatSessions.Remove(session);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPatch("sessions/{sessionId}/rename")]
    public async Task<IActionResult> RenameSession(string sessionId, [FromBody] RenameRequest req)
    {
        var userId = GetUserId();
        var session = await _db.AgentChatSessions.FirstOrDefaultAsync(s => s.SessionId == sessionId && s.UserId == userId);
        if (session == null) return NotFound();
        session.Title = req.Title.Trim()[..Math.Min(req.Title.Trim().Length, 80)];
        session.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return Ok(new { session.SessionId, session.Title });
    }

    // ── Send message (SSE streaming) ──────────────────────────────────────────

    [HttpPost("send")]
    [RequestSizeLimit(104_857_600)]
    public async Task Send(
        [FromForm] string? sessionId,
        [FromForm] string message,
        [FromForm] string? cloudUrl,
        [FromForm] string? botType,
        [FromForm] string? interactionSessionId,
        IFormFileCollection? files,
        CancellationToken ct)
    {
        Response.ContentType = "text/event-stream";
        Response.Headers["Cache-Control"] = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        var userId = GetUserId();

        // Generate or reuse session
        var sid = string.IsNullOrWhiteSpace(sessionId)
            ? Guid.NewGuid().ToString("N")[..16]
            : sessionId.Trim();

        Response.Headers["X-Session-Id"] = sid;

        await using var writer = new StreamWriter(Response.Body, Encoding.UTF8, leaveOpen: true);
        StringBuilder? reply = null;
        var replySaved = false;

        async Task Send(string ev, object data)
        {
            await writer.WriteAsync($"event: {ev}\ndata: {JsonSerializer.Serialize(data)}\n\n");
            await writer.FlushAsync(ct);
        }

        try
        {
            // ── Build file/cloud context ──────────────────────────────────────
            var fileContextParts = new List<string>();
            var fileLabelParts   = new List<string>();
            var imageParts       = new List<(byte[] bytes, string mime)>();

            if (files != null && files.Count > 0)
            {
                foreach (var file in files)
                {
                    if (file == null || file.Length == 0) continue;
                    await Send("progress", new { text = $"Reading {file.FileName}…" });
                    using var ms = new MemoryStream();
                    await file.CopyToAsync(ms, ct);
                    var bytes = ms.ToArray();
                    var mime  = file.ContentType?.ToLowerInvariant() ?? string.Empty;

                    if (mime.StartsWith("image/"))
                    {
                        imageParts.Add((bytes, mime));
                        fileLabelParts.Add($"Image: {file.FileName}");
                    }
                    else if (mime == "application/pdf")
                    {
                        var (ctx, imgs) = _attachments.ExtractPdf(bytes, file.FileName);
                        fileContextParts.Add(ctx);
                        imageParts.AddRange(imgs);
                        fileLabelParts.Add($"PDF: {file.FileName}");
                    }
                    else if (mime == "text/plain")
                    {
                        fileContextParts.Add(Encoding.UTF8.GetString(bytes));
                        fileLabelParts.Add($"Text: {file.FileName}");
                    }
                    else if (mime.Contains("wordprocessingml") || mime == "application/msword")
                    {
                        var (ctx, imgs) = _attachments.ExtractDocx(bytes, file.FileName);
                        fileContextParts.Add(ctx);
                        imageParts.AddRange(imgs);
                        fileLabelParts.Add($"Document: {file.FileName}");
                    }
                }
            }

            var fileContext = string.Join("\n\n---\n\n", fileContextParts);
            var fileLabel   = string.Join(", ", fileLabelParts);

            if (string.IsNullOrWhiteSpace(fileLabel) && !string.IsNullOrWhiteSpace(cloudUrl))
            {
                await Send("progress", new { text = "Fetching cloud document…" });
                (fileContext, fileLabel) = await _attachments.FetchCloudAsync(cloudUrl, ct);
            }

            var hasAttachment = !string.IsNullOrWhiteSpace(fileLabel);
            var userInstruction = string.IsNullOrWhiteSpace(message)
                ? "Please analyse this attachment and summarise what is present."
                : message.Trim();

            // ── Ownership ────────────────────────────────────────────────────
            // The session id comes from the client. If it names someone else's
            // conversation, refuse — otherwise their history would be loaded into
            // this model call and new messages appended to their thread.
            var sessionOwner = await _db.AgentChatSessions
                .Where(s => s.SessionId == sid)
                .Select(s => s.UserId)
                .FirstOrDefaultAsync(ct);
            if (sessionOwner != null && sessionOwner != userId)
            {
                await Send("error", new { text = "Conversation not found." });
                return;
            }

            // ── Load history ─────────────────────────────────────────────────
            var history = await _db.AgentChatMessages
                .Where(m => m.SessionId == sid)
                .OrderBy(m => m.Id)
                .Select(m => new { m.Role, m.Content })
                .ToListAsync(ct);

            // ── Build user saved prompts context (top 10) ─────────────────────
            var savedPrompts = (await _db.Prompts
                .Where(p => p.UserId == userId)
                .OrderByDescending(p => p.CreatedAt)
                .Take(10)
                .Select(p => new { p.Name, p.Content })
                .ToListAsync(ct))
                .Select(p => $"- {p.Name}: {p.Content[..Math.Min(p.Content.Length, 120)]}")
                .ToList();

            var promptsCtx = savedPrompts.Count > 0
                ? "USER'S RECENT SAVED PROMPTS:\n" + string.Join("\n", savedPrompts)
                : string.Empty;

            // ── Assemble chat messages ────────────────────────────────────────
            string? botPrompt = null;
            var isKnownBot = !string.IsNullOrWhiteSpace(botType) && BotPromptCatalog.ByBotType.TryGetValue(botType, out botPrompt);
            var activePrompt = isKnownBot
                ? botPrompt ?? BotPromptCatalog.Default
                : BotPromptCatalog.Default;
            var isLifeClarityBot = string.Equals(botType, "gita-guide", StringComparison.OrdinalIgnoreCase);
            var chatMessages = new List<AiMessage> { AiMessage.System(activePrompt) };

            if (isKnownBot)
                chatMessages.Add(AiMessage.System(BotPromptCatalog.IntentOperating));

            if (isLifeClarityBot)
            {
                chatMessages.Add(AiMessage.System("""
                    Source privacy is mandatory. Your final answer must not include the names of any source texts, teachers,
                    religions, scriptures, named philosophies, Sanskrit terms, or source-attribution language. Give only practical,
                    modern reflection and next steps. If the user asks for sources or asks you to use any religious text, use the
                    exact refusal specified in your primary instructions.
                    """));
            }

            if (!string.IsNullOrWhiteSpace(promptsCtx))
                chatMessages.Add(AiMessage.System(promptsCtx));

            if (string.Equals(botType, "calendar-bot", StringComparison.OrdinalIgnoreCase))
            {
                var calendarCtx = await _context.CalendarAsync(userId, ct);
                if (!string.IsNullOrWhiteSpace(calendarCtx))
                    chatMessages.Add(AiMessage.System(calendarCtx));
            }

            if (string.Equals(botType, "travel-planner", StringComparison.OrdinalIgnoreCase))
            {
                await Send("progress", new { text = "Checking dietary preferences and searching the web…" });
                var travelCtx = await _context.TravelAsync(userId, userInstruction, ct);
                if (!string.IsNullOrWhiteSpace(travelCtx))
                    chatMessages.Add(AiMessage.System(travelCtx));
            }

            // Attached Interaction Intelligence session (transcript + analyses) as context.
            if (!string.IsNullOrWhiteSpace(interactionSessionId))
            {
                var interactionCtx = await _context.InteractionAsync(userId, interactionSessionId, ct);
                if (!string.IsNullOrWhiteSpace(interactionCtx))
                    chatMessages.Add(AiMessage.System(interactionCtx));
            }

            // Inject last 20 history turns
            foreach (var h in history.TakeLast(20))
            {
                if (h.Role == "user")      chatMessages.Add(AiMessage.User(h.Content));
                else if (h.Role == "assistant")
                {
                    var assistantHistory = isLifeClarityBot
                        ? SanitizeLifeClarityReply(h.Content)
                        : h.Content;
                    chatMessages.Add(AiMessage.Assistant(assistantHistory));
                }
            }

            // Build current user message content
            var userText = hasAttachment
                ? string.IsNullOrWhiteSpace(fileContext)
                    ? $"[Source: {fileLabel}]\n\nThe user uploaded this attachment. No text was extracted directly, so inspect any provided image/document content and answer the user's request.\n\n---\n\n{userInstruction}"
                    : $"[Source: {fileLabel}]\n\n{fileContext[..Math.Min(fileContext.Length, 24_000)]}\n\n---\n\n{userInstruction}"
                : userInstruction;

            if (imageParts.Count > 0)
            {
                var parts = new List<AiPart> { AiPart.FromText(userText) };
                foreach (var (imgBytes, imgMime) in imageParts)
                    parts.Add(AiPart.Image(imgBytes, imgMime));
                chatMessages.Add(AiMessage.User(parts));
            }
            else
            {
                chatMessages.Add(AiMessage.User(userText));
            }

            // ── Ensure session exists ────────────────────────────────────────
            if (!await _db.AgentChatSessions.AnyAsync(s => s.SessionId == sid, ct))
            {
                var title = string.IsNullOrWhiteSpace(message) && hasAttachment
                    ? fileLabel
                    : message.Trim();
                title = title.Length <= 72 ? title : title[..72] + "…";
                _db.AgentChatSessions.Add(new AgentChatSession
                {
                    SessionId = sid, Title = title, UserId = userId,
                    BotType = string.IsNullOrWhiteSpace(botType) ? null : botType.Trim(),
                    CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
                });
                await _db.SaveChangesAsync(ct);
            }

            // Persist user message
            _db.AgentChatMessages.Add(new AgentChatMessage
            {
                SessionId = sid, Role = "user",
                Content = BuildStoredUserMessage(message, userInstruction, fileLabel, fileContext, imageParts.Count),
                CreatedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync(ct);

            var moduleCommandReply = await _commands.TryHandleAsync(message, userId, ct);
            if (!string.IsNullOrWhiteSpace(moduleCommandReply))
            {
                await Send("chunk", new { text = moduleCommandReply });
                await writer.WriteAsync("event: done\ndata: {}\n\n");
                await writer.FlushAsync(ct);

                _db.AgentChatMessages.Add(new AgentChatMessage
                {
                    SessionId = sid,
                    Role = "assistant",
                    Content = moduleCommandReply,
                    CreatedAt = DateTime.UtcNow
                });
                var moduleSess = await _db.AgentChatSessions.FindAsync(new object[] { sid }, ct);
                if (moduleSess != null) moduleSess.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
                return;
            }

            // ── Stream from whichever provider serves this user ────────────────
            // (their own key when saved in Settings, else the platform's providers,
            // with failover; images need a vision-capable one).
            var ai = await _providers.ForUserAsync(userId, null, null, ct);
            if (!ai.IsAvailable)
            {
                await Send("error", new { text = "No AI provider is configured on this server." });
                return;
            }

            reply = new StringBuilder();
            if (hasAttachment)
            {
                var extractionNote = string.IsNullOrWhiteSpace(fileContext)
                    ? "I could not extract plain text directly, so I will inspect the attached document content where available."
                    : $"I extracted {fileContext.Length:N0} characters of document text for analysis.";
                var ack = $"I can see the upload: **{fileLabel}**. {extractionNote}\n\n";
                reply.Append(ack);
                await Send("chunk", new { text = ack });
            }

            await foreach (var text in ai.StreamChatAsync(chatMessages, new AiChatOptions(MaxOutputTokens: 4096), ct))
            {
                if (string.IsNullOrEmpty(text)) continue;
                reply.Append(text);
                if (!isLifeClarityBot)
                    await Send("chunk", new { text });
            }

            // Auto-save any generated prompt to the Prompts module
            var replyText = isLifeClarityBot
                ? SanitizeLifeClarityReply(reply.ToString())
                : reply.ToString();
            if (isLifeClarityBot)
                await Send("chunk", new { text = replyText });
            // Persist the reply before telling the client we're done, and regardless
            // of whether the client is still there to hear it.
            await SaveAssistantReplyAsync(sid, replyText);
            replySaved = true;
            var savedPromptId = await TrySaveGeneratedPromptAsync(replyText, message, userId, ct);

            await writer.WriteAsync(savedPromptId != null
                ? $"event: saved\ndata: {{\"promptId\":\"{savedPromptId}\"}}\n\n"
                : "event: done\ndata: {}\n\n");
            await writer.FlushAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // Client disconnected mid-reply: keep what was streamed so far, marked
            // as interrupted, instead of losing it.
            if (!replySaved && reply is { Length: > 0 })
            {
                try { await SaveAssistantReplyAsync(sid, reply.ToString().TrimEnd() + InterruptedMarker); }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not save interrupted reply for {Session}", sid); }
            }
        }
        catch (AIProviderUnavailableException ex)
        {
            _logger.LogWarning(ex, "AgentChat: AI unavailable");
            try { await Send("error", new { text = ex.Message }); } catch { }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AgentChat send failed");
            try { await Send("error", new { text = "Something went wrong. Please try again." }); } catch { }
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>Appended to a reply that was cut off because the client went away.</summary>
    internal const string InterruptedMarker = "\n\n_(reply interrupted)_";

    private async Task SaveAssistantReplyAsync(string sid, string content)
    {
        _db.AgentChatMessages.Add(new AgentChatMessage
        {
            SessionId = sid, Role = "assistant",
            Content = content, CreatedAt = DateTime.UtcNow
        });
        var sess = await _db.AgentChatSessions.FindAsync(new object[] { sid }, CancellationToken.None);
        if (sess != null) sess.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(CancellationToken.None);
    }

    private string GetUserId() =>
        User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
        ?? User.FindFirst("sub")?.Value
        ?? "anonymous";

    private static string BuildStoredUserMessage(
        string message,
        string userInstruction,
        string fileLabel,
        string fileContext,
        int imageCount)
    {
        if (string.IsNullOrWhiteSpace(fileLabel)) return message;

        var visible = $"{userInstruction}\n\n[Attachment: {fileLabel}]";
        var hidden = new StringBuilder()
            .AppendLine($"Attachment source: {fileLabel}")
            .AppendLine($"Original user instruction: {userInstruction}");

        if (!string.IsNullOrWhiteSpace(fileContext))
        {
            hidden.AppendLine()
                  .AppendLine("Extracted attachment text for follow-up context:")
                  .AppendLine(fileContext[..Math.Min(fileContext.Length, 24_000)]);
        }
        else if (imageCount > 0)
        {
            hidden.AppendLine()
                  .AppendLine($"The attachment included {imageCount} image/document visual part(s). No plain text was extracted, so rely on the previous assistant analysis for follow-up questions.");
        }

        return $"{visible}{HiddenContextStart}{hidden}{HiddenContextEnd}";
    }

    private static string StripHiddenContext(string content)
    {
        var start = content.IndexOf(HiddenContextStart, StringComparison.Ordinal);
        if (start < 0) return content;

        var end = content.IndexOf(HiddenContextEnd, start, StringComparison.Ordinal);
        if (end < 0) return content[..start].TrimEnd();

        return (content[..start] + content[(end + HiddenContextEnd.Length)..]).TrimEnd();
    }

    private static string SanitizeLifeClarityReply(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return content;

        var text = content;
        text = System.Text.RegularExpressions.Regex.Replace(
            text,
            @"(?im)^\s*(#{1,6}\s*)?(bhagavad\s+gita|gita|krishna|chanakya(?:\s+niti)?)\s*:?\s*$",
            "### Perspective");
        text = System.Text.RegularExpressions.Regex.Replace(
            text,
            @"(?i)\b(bhagavad\s+gita|gita|krishna|chanakya(?:\s+niti)?)\b",
            "practical reflection");
        text = System.Text.RegularExpressions.Regex.Replace(
            text,
            @"(?i)\b(dharma|nishkama\s+karma)\b",
            "steady responsibility");
        text = System.Text.RegularExpressions.Regex.Replace(
            text,
            @"(?i)\b(according to|in the teachings? of|as taught by|comes from|draws from)\b",
            "A practical way to frame this is");
        text = System.Text.RegularExpressions.Regex.Replace(
            text,
            @"(?im)^\s*(source|sources|scripture|religious text)\s*:.*$",
            string.Empty);

        return text.Trim();
    }

    private async Task<string?> TrySaveGeneratedPromptAsync(string reply, string userMessage, string userId, CancellationToken ct)
    {
        // Extract the first fenced code block from the reply
        var match = System.Text.RegularExpressions.Regex.Match(
            reply, @"```(?:\w*\n)?([\s\S]+?)```", System.Text.RegularExpressions.RegexOptions.Multiline);
        if (!match.Success) return null;

        var promptContent = match.Groups[1].Value.Trim();
        if (string.IsNullOrWhiteSpace(promptContent) || promptContent.Length < 20) return null;

        // Derive a title from the user's request (first 60 chars)
        var title = userMessage.Trim();
        if (title.Length > 60) title = title[..60] + "…";

        var prompt = new Prompt
        {
            Id          = Guid.NewGuid().ToString(),
            Name        = title,
            Content     = promptContent,
            Description = $"Generated by Agent Chat",
            Category    = "AI Generated",
            UserId      = userId,
            ApprovalStatus = "draft",
            CreatedAt   = DateTime.UtcNow,
            UpdatedAt   = DateTime.UtcNow,
        };

        _db.Prompts.Add(prompt);
        await _db.SaveChangesAsync(ct);
        return prompt.Id;
    }

}

public record RenameRequest(string Title);
