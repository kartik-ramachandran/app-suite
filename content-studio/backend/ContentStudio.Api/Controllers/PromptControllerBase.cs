using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ContentStudio.Api.Data;
using ContentStudio.Api.Models;
using ContentStudio.Api.Services;
using System.Security.Claims;

namespace ContentStudio.Api.Controllers;

/// <summary>
/// Shared by the controllers that serve /api/Prompts. The routes are one
/// surface; the code is split by area so each controller only takes the
/// services it uses. Every derived controller declares [Route("api/Prompts")].
/// </summary>
[Authorize]
[ApiController]
[EnableRateLimiting("ai-generation")]
public abstract class PromptControllerBase : ControllerBase
{
    protected readonly PromptDbContext _context;
    protected readonly ILogger _logger;

    protected PromptControllerBase(PromptDbContext context, ILogger logger)
    {
        _context = context;
        _logger = logger;
    }

    /// <summary>A persona the caller may use: their own, a public one, or a built-in template.</summary>
    protected Task<Persona?> FindUsablePersonaAsync(int personaId)
    {
        var userId = GetCurrentUserId();
        return _context.Personas.AsNoTracking().FirstOrDefaultAsync(p =>
            p.Id == personaId && (p.UserId == userId || p.IsPublic || p.IsTemplate));
    }

    protected string GetCurrentUserId()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return userIdClaim ?? string.Empty;
    }

    protected async Task CreatePromptVersionAsync(Prompt prompt, string userId, string status, string? changeNote)
    {
        var version = new PromptVersion
        {
            PromptId = prompt.Id,
            UserId = userId,
            VersionNumber = prompt.CurrentVersion,
            Name = prompt.Name,
            Content = prompt.Content,
            Category = prompt.Category,
            Description = prompt.Description,
            Status = status,
            ChangeNote = changeNote,
            CreatedAt = DateTime.UtcNow
        };

        _context.PromptVersions.Add(version);
        await _context.SaveChangesAsync();
    }

    protected async Task LogPromptAuditAsync(string promptId, string userId, string eventType, object details)
    {
        _context.PromptAuditEvents.Add(new PromptAuditEvent
        {
            PromptId = promptId,
            UserId = userId,
            EventType = eventType,
            DetailsJson = System.Text.Json.JsonSerializer.Serialize(details),
            CreatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();
    }

    protected async Task<ActionResult?> CheckContentModeration(IAIService ai, params string?[] texts)
    {
        foreach (var text in texts)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            var moderation = await ai.ModerateContentAsync(text, ct: HttpContext.RequestAborted);
            if (moderation.IsFlagged)
            {
                _logger.LogWarning("Content moderation flagged input: {Categories}", string.Join(", ", moderation.FlaggedCategories));
                return BadRequest(new { error = "content_violation", message = "Sorry, we can't help with that. Your request contains content that violates our usage policy. Please try a different request." });
            }
        }
        return null;
    }

    protected static string Clip(string? s, int max) =>
        string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s[..max] + "…");
}
