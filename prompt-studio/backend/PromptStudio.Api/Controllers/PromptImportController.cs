using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PromptStudio.Api.Data;
using PromptStudio.Api.Models;
using PromptStudio.Api.Services;
using System.Security.Claims;

namespace PromptStudio.Api.Controllers;

/// <summary>Importing prompts out of ChatGPT/Claude exports and pasted conversations.</summary>
[Route("api/Prompts")]
public class PromptImportController : PromptControllerBase
{
    private readonly IAIService _aiService;

    public PromptImportController(
        PromptDbContext context,
        ILogger<PromptImportController> logger,
        IAIService aiService)
        : base(context, logger)
    {
        _aiService = aiService;
    }

    // POST /api/prompts/import-conversations
    //
    // Takes a ChatGPT or Claude data export and mines the system prompts and
    // repeated instructions out of it. The acquisition funnel: someone arrives
    // with two years of prompting already done and leaves with a library.
    [HttpPost("import-conversations")]
    [RequestSizeLimit(50_000_000)]
    public async Task<ActionResult> ImportConversations([FromBody] ImportConversationsRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.RawJson))
            return BadRequest(new { error = "Nothing to import." });

        List<ConversationImportCandidate> candidates;
        try
        {
            candidates = ConversationImporter.Parse(request.RawJson, request.MaxCandidates);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Conversation import parse failed");
            return BadRequest(new
            {
                error = "That file could not be read as a ChatGPT or Claude export.",
                message = ClientErrors.Message(ex, "Check that it is the conversations.json from the export.")
            });
        }

        if (candidates.Count == 0)
            return Ok(new
            {
                format = ConversationImporter.DetectFormat(request.RawJson),
                candidates = Array.Empty<object>(),
                message = "The file parsed, but no reusable prompts stood out in it."
            });

        return Ok(new
        {
            format = ConversationImporter.DetectFormat(request.RawJson),
            found = candidates.Count,
            candidates = candidates.Select(c => new
            {
                c.Title,
                c.Content,
                c.Source,
                c.OccurrenceCount,
                c.ConversationTitle,
                c.CreatedAt,
                suggestedCategory = c.SuggestedCategory
            })
        });
    }

    // POST /api/prompts/import-conversations/save - keep the ones they picked
    [HttpPost("import-conversations/save")]
    public async Task<ActionResult> SaveImportedPrompts([FromBody] SaveImportedPromptsRequest request)
    {
        var userId = GetCurrentUserId();

        if (request.Prompts == null || request.Prompts.Count == 0)
            return BadRequest(new { error = "Nothing selected to save." });

        if (request.Prompts.Count > 100)
            return BadRequest(new { error = "Import at most 100 prompts at a time." });

        // Don't create a second copy of something already in the library.
        var existingContent = await _context.Prompts
            .Where(p => p.UserId == userId && p.IsActive)
            .Select(p => p.Content)
            .ToListAsync();
        var existingSet = existingContent.Select(Normalize).ToHashSet();

        var created = new List<Prompt>();
        var skipped = 0;

        foreach (var item in request.Prompts)
        {
            if (string.IsNullOrWhiteSpace(item.Content)) { skipped++; continue; }
            if (!existingSet.Add(Normalize(item.Content))) { skipped++; continue; }

            var prompt = new Prompt
            {
                Name = string.IsNullOrWhiteSpace(item.Name) ? "Imported prompt" : Clip(item.Name, 200),
                Content = item.Content,
                Category = item.Category ?? "Imported",
                Description = item.Description,
                UserId = userId,
                IsActive = true
            };
            _context.Prompts.Add(prompt);
            created.Add(prompt);
        }

        await _context.SaveChangesAsync();

        return Ok(new
        {
            imported = created.Count,
            skipped,
            prompts = created.Select(p => new { p.Id, p.Name, p.Category })
        });
    }

    /// <summary>Whitespace- and case-insensitive key for duplicate detection.</summary>
    private static string Normalize(string s) =>
        System.Text.RegularExpressions.Regex.Replace(s.Trim().ToLowerInvariant(), @"\s+", " ");

    [HttpPost("import-from-conversation")]
    public async Task<IActionResult> ImportFromConversation([FromBody] ImportFromConversationRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ConversationText))
            return BadRequest(new { error = "Conversation text is required" });

        try
        {
            var truncated = request.ConversationText[..Math.Min(4000, request.ConversationText.Length)];
            var systemPrompt =
                "You are a prompt engineering expert. A user has pasted the following conversation with an AI assistant.\n" +
                "Extract or reconstruct the best reusable prompt from that conversation.\n" +
                "Return ONLY a JSON object with these exact fields (no markdown, no extra text):\n" +
                "{\n" +
                "  \"name\": \"<short descriptive title, max 60 chars>\",\n" +
                "  \"prompt\": \"<cleaned reusable prompt text — the user's intent, not the AI response>\",\n" +
                "  \"category\": \"<one of: Writing, Coding, Marketing, Research, Analysis, Education, Creative, Business, Other>\",\n" +
                "  \"difficulty\": \"<one of: beginner, intermediate, advanced>\",\n" +
                "  \"description\": \"<one sentence explaining what this prompt is for>\"\n" +
                "}\n\n" +
                "Conversation:\n" + truncated;

            var response = await _aiService.TestPromptAsync(new PromptTestRequest { PromptContent = systemPrompt }, HttpContext.RequestAborted);
            var rawJson = response.Result;

            var json = LlmJson.ExtractJsonBlock(rawJson);

            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;

            return Ok(new
            {
                name = root.GetProperty("name").GetString() ?? "Imported Prompt",
                prompt = root.GetProperty("prompt").GetString() ?? "",
                category = root.TryGetProperty("category", out var cat) ? cat.GetString() : "Other",
                difficulty = root.TryGetProperty("difficulty", out var diff) ? diff.GetString() : "beginner",
                description = root.TryGetProperty("description", out var desc) ? desc.GetString() : ""
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error importing from conversation");
            return StatusCode(500, new { error = "Failed to extract prompt", message = ClientErrors.Message(ex, "Please try again in a moment.") });
        }
    }
}
