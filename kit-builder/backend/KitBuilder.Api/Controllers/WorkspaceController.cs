using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using KitBuilder.Api.Data;
using KitBuilder.Api.Services;
using System.Security.Claims;

namespace KitBuilder.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
[EnableRateLimiting("ai-generation")]
public class WorkspaceController : ControllerBase
{
    private readonly IAIProviderFactory _providers;
    private readonly WorkspaceService _workspaceService;
    private readonly PromptDbContext _db;
    private readonly ILogger<WorkspaceController> _logger;

    public WorkspaceController(WorkspaceService workspaceService, PromptDbContext db, ILogger<WorkspaceController> logger, IAIProviderFactory providers)
    {
        _providers = providers;
        _workspaceService = workspaceService;
        _db = db;
        _logger = logger;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpPost("generate")]
    public async Task<ActionResult> Generate([FromBody] WorkspaceGenerateRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Description))
            return BadRequest(new { message = "Description is required" });

        var settings = await _providers.GetSettingsAsync(UserId);

        var model = req.ModelId ?? settings?.ModelId;
        // The user's own provider (saved key, or one sent by an older client), else the platform's.
        string? apiKey = null;
        IAIService? serviceOverride = _providers.ForUser(settings, req.UserApiKey, model);

        try
        {
            var kit = await _workspaceService.GenerateAsync(req.Description, apiKey, model, serviceOverride, ct: HttpContext.RequestAborted);
            return Ok(new
            {
                personas = kit.Personas.Select(p => new { p.Name, p.Description, p.SystemPrompt, p.Expertise, p.Tone, p.Category }),
                agents = kit.Agents.Select(a => new { a.Name, a.Description, a.Instructions, a.EnabledTools }),
                skills = kit.Skills.Select(s => new { s.Name, s.Description, s.Instruction, s.Category, s.Tags }),
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ClientErrors.Message(ex, "Please try again in a moment.") });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Workspace generation failed");
            return StatusCode(500, new { message = "Generation failed. Please try again." });
        }
    }
}

public class WorkspaceGenerateRequest
{
    public required string Description { get; set; }
    public string? UserApiKey { get; set; }
    public string? ModelId { get; set; }
}
