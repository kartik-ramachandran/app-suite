using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PromptStudio.Api.Data;
using PromptStudio.Api.Models;
using PromptStudio.Api.Services;
using System.Security.Claims;

namespace PromptStudio.Api.Controllers;

/// <summary>The public library, and sharing a prompt to it.</summary>
[Route("api/Prompts")]
public class PublicPromptsController : PromptControllerBase
{
    public PublicPromptsController(
        PromptDbContext context,
        ILogger<PublicPromptsController> logger)
        : base(context, logger)
    {
    }

    [AllowAnonymous]
    [HttpGet("public")]
    public async Task<ActionResult<IEnumerable<PublicPromptDto>>> GetPublicPrompts(
        [FromQuery] string? category = null,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = "recent",
        [FromQuery] string? difficulty = null)
    {
        // All public prompts come from DB — templates are seeded in on startup with stable IDs
        var query = _context.Prompts
            .Include(p => p.User)
            .Where(p => p.IsPublic && p.IsActive);

        if (!string.IsNullOrEmpty(category))
            query = query.Where(p => p.Category != null && p.Category.ToLower() == category.ToLower());

        if (!string.IsNullOrEmpty(search))
        {
            var s = search.ToLower();
            query = query.Where(p =>
                p.Name.ToLower().Contains(s) ||
                p.Content.ToLower().Contains(s) ||
                (p.Description != null && p.Description.ToLower().Contains(s)));
        }

        if (!string.IsNullOrEmpty(difficulty))
            query = query.Where(p => p.Difficulty != null && p.Difficulty.ToLower() == difficulty.ToLower());

        var ordered = sortBy?.ToLower() switch
        {
            "popular" => query.OrderByDescending(p => p.UsageCount),
            "likes"   => query.OrderByDescending(p => p.LikeCount),
            _         => query.OrderByDescending(p => p.CreatedAt),
        };

        var prompts = await ordered.Take(50).ToListAsync();

        var result = prompts.Select(p => new PublicPromptDto
        {
            Id = p.Id,
            Name = p.Name,
            Content = p.Content,
            Category = p.Category,
            Description = p.Description,
            IsTemplate = p.IsTemplate,
            UsageCount = p.UsageCount,
            LikeCount = p.LikeCount,
            CreatedAt = p.CreatedAt,
            Difficulty = p.Difficulty,
            AuthorName = p.User?.Name ?? "GenPrompt",
            AuthorPicture = p.User?.ProfilePicture
        });

        return Ok(result);
    }

    [AllowAnonymous]
    [HttpGet("public/categories")]
    public async Task<ActionResult<IEnumerable<string>>> GetPublicCategories()
    {
        var categories = await _context.Prompts
            .Where(p => p.IsPublic && p.IsActive && !string.IsNullOrEmpty(p.Category))
            .Select(p => p.Category!)
            .Distinct()
            .OrderBy(c => c)
            .ToListAsync();

        return Ok(categories);
    }

    [AllowAnonymous]
    [HttpGet("public/{id}")]
    public async Task<ActionResult<PublicPromptDto>> GetPublicPrompt(string id)
    {
        var prompt = await _context.Prompts
            .Include(p => p.User)
            .FirstOrDefaultAsync(p => p.Id == id && p.IsPublic && p.IsActive);

        if (prompt == null)
        {
            return NotFound();
        }

        return Ok(new PublicPromptDto
        {
            Id = prompt.Id,
            Name = prompt.Name,
            Content = prompt.Content,
            Category = prompt.Category,
            Description = prompt.Description,
            IsTemplate = prompt.IsTemplate,
            UsageCount = prompt.UsageCount,
            LikeCount = prompt.LikeCount,
            CreatedAt = prompt.CreatedAt,
            Difficulty = prompt.Difficulty,
            AuthorName = prompt.User?.Name ?? "Anonymous",
            AuthorPicture = prompt.User?.ProfilePicture
        });
    }

    [HttpPost("public/{id}/use")]
    public async Task<IActionResult> UsePublicPrompt(string id)
    {
        var prompt = await _context.Prompts.FirstOrDefaultAsync(p => p.Id == id && p.IsPublic && p.IsActive);
        if (prompt == null)
        {
            return NotFound();
        }

        prompt.UsageCount++;
        await _context.SaveChangesAsync();

        return Ok(new { usageCount = prompt.UsageCount });
    }

    [AllowAnonymous]
    [HttpPost("public/{id}/like")]
    public async Task<IActionResult> LikePublicPrompt(string id)
    {
        var prompt = await _context.Prompts.FirstOrDefaultAsync(p => p.Id == id && p.IsPublic && p.IsActive);
        if (prompt == null)
        {
            return NotFound();
        }

        prompt.LikeCount++;
        await _context.SaveChangesAsync();

        return Ok(new { likeCount = prompt.LikeCount });
    }

    [HttpPost("{id}/share")]
    public async Task<IActionResult> SharePrompt(string id)
    {
        var userId = GetCurrentUserId();
        var prompt = await _context.Prompts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId);

        if (prompt == null)
        {
            return NotFound();
        }

        prompt.IsPublic = true;
        if (prompt.RequiresApproval && prompt.ApprovalStatus == "draft")
            prompt.ApprovalStatus = "pending";
        prompt.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        await LogPromptAuditAsync(prompt.Id, userId, "shared", new { prompt.Name, prompt.ApprovalStatus });

        return Ok(new { message = "Prompt shared to public library", isPublic = true });
    }

    [HttpPost("{id}/unshare")]
    public async Task<IActionResult> UnsharePrompt(string id)
    {
        var userId = GetCurrentUserId();
        var prompt = await _context.Prompts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId);

        if (prompt == null)
        {
            return NotFound();
        }

        prompt.IsPublic = false;
        prompt.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        await LogPromptAuditAsync(prompt.Id, userId, "unshared", new { prompt.Name });

        return Ok(new { message = "Prompt removed from public library", isPublic = false });
    }
}
