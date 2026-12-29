using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Research.Api.Data;
using Research.Api.Models;
using Research.Api.Services;
using System.Security.Claims;

namespace Research.Api.Controllers;

/// <summary>Prompt CRUD, trash, categories and bulk actions.</summary>
[Route("api/Prompts")]
public class PromptsController : PromptControllerBase
{
    private readonly KnowledgeWeaverService _weaver;
    private readonly TeamService _teams;

    public PromptsController(
        PromptDbContext context,
        ILogger<PromptsController> logger,
        KnowledgeWeaverService weaver,
        TeamService teams)
        : base(context, logger)
    {
        _weaver = weaver;
        _teams = teams;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<Prompt>>> GetPrompts([FromQuery] int skip = 0, [FromQuery] int take = Paging.DefaultTake)
    {
        var userId = GetCurrentUserId();
        return await _context.Prompts.AsNoTracking().Where(p => p.IsActive && p.UserId == userId)
            .OrderByDescending(p => p.UpdatedAt).ThenBy(p => p.Id).Page(skip, take).ToListAsync();
    }

    [HttpGet("deleted")]
    public async Task<ActionResult<IEnumerable<Prompt>>> GetDeletedPrompts([FromQuery] int skip = 0, [FromQuery] int take = Paging.DefaultTake)
    {
        var userId = GetCurrentUserId();
        return await _context.Prompts.AsNoTracking().Where(p => !p.IsActive && p.UserId == userId)
            .OrderByDescending(p => p.UpdatedAt).ThenBy(p => p.Id).Page(skip, take).ToListAsync();
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<Prompt>> GetPrompt(string id)
    {
        var userId = GetCurrentUserId();
        var prompt = await _context.Prompts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId);

        if (prompt == null)
        {
            return NotFound();
        }

        return prompt;
    }

    [HttpGet("categories")]
    public async Task<ActionResult<IEnumerable<string>>> GetCategories()
    {
        var userId = GetCurrentUserId();
        var categories = await _context.Prompts
            .Where(p => p.IsActive && p.UserId == userId && !string.IsNullOrEmpty(p.Category))
            .Select(p => p.Category!)
            .Distinct()
            .ToListAsync();

        return categories;
    }

    [HttpPost]
    public async Task<ActionResult<Prompt>> CreatePrompt(Prompt prompt)
    {
        var userId = GetCurrentUserId();
        prompt.UserId = userId;
        prompt.CreatedAt = DateTime.UtcNow;
        prompt.UpdatedAt = DateTime.UtcNow;
        prompt.CurrentVersion = Math.Max(prompt.CurrentVersion, 1);
        prompt.ApprovalStatus = prompt.RequiresApproval ? "pending" : (string.IsNullOrWhiteSpace(prompt.ApprovalStatus) ? "draft" : prompt.ApprovalStatus);

        _context.Prompts.Add(prompt);
        await _context.SaveChangesAsync();
        await CreatePromptVersionAsync(prompt, userId, prompt.ApprovalStatus, "Initial version");
        await LogPromptAuditAsync(prompt.Id, userId, "created", new { prompt.Name, prompt.Category, prompt.RequiresApproval, prompt.IsPublic });

        await _weaver.CaptureAsync(userId, prompt.Name, $"{prompt.Content}\n\n{prompt.Description}".Trim(), "prompts", "created", $"prompt:{prompt.Id}");

        return CreatedAtAction(nameof(GetPrompt), new { id = prompt.Id }, prompt);
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> UpdatePrompt(string id, Prompt prompt)
    {
        if (id != prompt.Id)
        {
            return BadRequest();
        }

        var existingPrompt = await _context.Prompts.FindAsync(id);
        if (existingPrompt == null)
        {
            return NotFound();
        }

        // Ownership check. Without this any authenticated user could edit any
        // prompt by guessing an id; team members reach team prompts through
        // their role instead.
        var userId = GetCurrentUserId();
        if (existingPrompt.UserId != userId)
        {
            if (existingPrompt.TeamId == null) return Forbid();

            var role = await _teams.RoleOfAsync(existingPrompt.TeamId, userId);
            if (!TeamRoles.CanEdit(role)) return Forbid();
        }

        // An editor on an approval-gated team proposes rather than commits.
        if (await _teams.RequiresApprovalAsync(existingPrompt, userId))
        {
            var pending = new PromptApproval
            {
                PromptId = existingPrompt.Id,
                TeamId = existingPrompt.TeamId!,
                RequestedByUserId = userId,
                BaseContent = existingPrompt.Content,
                BaseVersion = existingPrompt.CurrentVersion,
                ProposedName = prompt.Name,
                ProposedContent = prompt.Content,
                ProposedCategory = prompt.Category,
                ProposedDescription = prompt.Description,
                ChangeNote = "Submitted from the prompt editor"
            };
            _context.PromptApprovals.Add(pending);
            await _context.SaveChangesAsync();

            await LogPromptAuditAsync(existingPrompt.Id, userId, "approval-requested", new { pending.Id });

            return Accepted(new
            {
                status = "pending_approval",
                approvalId = pending.Id,
                message = "Your change was submitted for approval."
            });
        }

        existingPrompt.Name = prompt.Name;
        existingPrompt.Content = prompt.Content;
        existingPrompt.Category = prompt.Category;
        existingPrompt.Description = prompt.Description;
        existingPrompt.IsActive = prompt.IsActive;
        existingPrompt.IsTemplate = prompt.IsTemplate;
        existingPrompt.IsPublic = prompt.IsPublic;
        existingPrompt.Difficulty = prompt.Difficulty;
        existingPrompt.RequiresApproval = prompt.RequiresApproval;
        existingPrompt.ApprovalStatus = prompt.ApprovalStatus;
        existingPrompt.ApprovedAt = prompt.ApprovedAt;
        existingPrompt.CurrentVersion += 1;
        existingPrompt.UpdatedAt = DateTime.UtcNow;

        try
        {
            await _context.SaveChangesAsync();
            await CreatePromptVersionAsync(existingPrompt, existingPrompt.UserId, existingPrompt.ApprovalStatus, "Prompt updated");
            await LogPromptAuditAsync(existingPrompt.Id, existingPrompt.UserId, "updated", new { existingPrompt.Name, existingPrompt.CurrentVersion, existingPrompt.IsPublic, existingPrompt.RequiresApproval });

            await _weaver.CaptureAsync(existingPrompt.UserId, existingPrompt.Name, $"{existingPrompt.Content}\n\n{existingPrompt.Description}".Trim(), "prompts", "created", $"prompt:{existingPrompt.Id}");
        }
        catch (DbUpdateConcurrencyException)
        {
            if (!PromptExists(id))
            {
                return NotFound();
            }
            throw;
        }

        return NoContent();
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> DeletePrompt(string id)
    {
        var prompt = await _context.Prompts.FindAsync(id);
        if (prompt == null)
        {
            return NotFound();
        }

        // Same ownership rule as UpdatePrompt, one notch stricter for team
        // prompts: deleting needs a role that can manage the team, not just edit.
        var userId = GetCurrentUserId();
        if (prompt.UserId != userId)
        {
            if (prompt.TeamId == null) return NotFound();

            var role = await _teams.RoleOfAsync(prompt.TeamId, userId);
            if (!TeamRoles.CanManage(role)) return Forbid();
        }

        _context.Prompts.Remove(prompt);
        await _context.SaveChangesAsync();
        // Audit rows reference the prompt (and cascade with it), so a "deleted"
        // row can't be written after the delete — inserting one used to fail the
        // FK and turn a successful delete into a 500. Log it instead.
        _logger.LogInformation("Prompt {PromptId} deleted by {UserId}", prompt.Id, userId);

        return NoContent();
    }

    [HttpPost("bulk/delete")]
    public async Task<IActionResult> BulkDelete([FromBody] BulkOperationRequest request)
    {
        var userId = GetCurrentUserId();
        var prompts = await _context.Prompts
            .Where(p => request.Ids.Contains(p.Id) && p.UserId == userId)
            .ToListAsync();

        foreach (var prompt in prompts)
        {
            prompt.IsActive = false;
            prompt.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        return Ok(new { message = $"{prompts.Count} prompts moved to recycler" });
    }

    [HttpPost("bulk/share")]
    public async Task<IActionResult> BulkShare([FromBody] BulkOperationRequest request)
    {
        var userId = GetCurrentUserId();
        var prompts = await _context.Prompts
            .Where(p => request.Ids.Contains(p.Id) && p.UserId == userId)
            .ToListAsync();

        foreach (var prompt in prompts)
        {
            prompt.IsPublic = true;
            prompt.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        return Ok(new { message = $"{prompts.Count} prompts shared to public library" });
    }

    [HttpPost("bulk/unshare")]
    public async Task<IActionResult> BulkUnshare([FromBody] BulkOperationRequest request)
    {
        var userId = GetCurrentUserId();
        var prompts = await _context.Prompts
            .Where(p => request.Ids.Contains(p.Id) && p.UserId == userId)
            .ToListAsync();

        foreach (var prompt in prompts)
        {
            prompt.IsPublic = false;
            prompt.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        return Ok(new { message = $"{prompts.Count} prompts removed from public library" });
    }

    private bool PromptExists(string id)
    {
        return _context.Prompts.Any(e => e.Id == id);
    }
}
