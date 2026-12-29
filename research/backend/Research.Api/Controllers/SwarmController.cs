using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Research.Api.Data;
using Research.Api.Models;
using Research.Api.Services;
using System.Security.Claims;
using System.Text.Json;

namespace Research.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
[EnableRateLimiting("ai-generation")]
public class SwarmController : ControllerBase
{
    private readonly IAIProviderFactory _providers;
    private readonly SwarmService _swarmService;
    private readonly PromptDbContext _context;
    private readonly ILogger<SwarmController> _logger;

    public SwarmController(SwarmService swarmService, PromptDbContext context, ILogger<SwarmController> logger, IAIProviderFactory providers)
    {
        _providers = providers;
        _swarmService = swarmService;
        _context = context;
        _logger = logger;
    }

    private string GetUserId() => User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? string.Empty;

    [HttpPost("generate")]
    public async Task<ActionResult> Generate([FromBody] SwarmGenerateRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Intent))
            return BadRequest("Intent is required");

        // Resolve BYOK
        var userId = GetUserId();
        var userSettings = await _providers.GetSettingsAsync(userId);
        var model = req.ModelId ?? userSettings?.ModelId;
        // The user's own provider (saved key, or one sent by an older client), else the platform's.
        string? apiKey = null;
        IAIService? serviceOverride = _providers.ForUser(userSettings, req.UserApiKey, model);

        try
        {
            var result = await _swarmService.GenerateAsync(
                req.Intent,
                req.SelectedGoals ?? new List<string>(),
                req.AdditionalContext,
                req.AgentCount ?? 5,
                apiKey,
                model,
                req.UseWebSearch,
                serviceOverride,
                req.Perspectives,
                req.FileContext, ct: HttpContext.RequestAborted);

            // Save as execution record
            await _context.PromptExecutions.AddAsync(new PromptExecution
            {
                UserId = userId,
                PromptName = $"Swarm: {req.Intent[..Math.Min(req.Intent.Length, 50)]}",
                SystemPrompt = "Swarm generation",
                Model = model ?? "default",
                MessagesJson = JsonSerializer.Serialize(new { intent = req.Intent, goals = req.SelectedGoals }),
                TotalTokensUsed = 0
            });
            await _context.SaveChangesAsync();

            return Ok(new
            {
                agents = result.Agents.Select(a => new
                {
                    a.Perspective,
                    a.Prompt,
                    a.ConfidenceScore
                }),
                consensusPrompt = result.ConsensusPrompt,
                averageConfidence = result.AverageConfidence
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Swarm generation failed");
            return StatusCode(500, new { message = "Swarm generation failed. Please try again." });
        }
    }
}

public class SwarmGenerateRequest
{
    public required string Intent { get; set; }
    public List<string>? SelectedGoals { get; set; }
    public List<string>? Perspectives { get; set; }
    public string? AdditionalContext { get; set; }
    public string? FileContext { get; set; }
    public int? AgentCount { get; set; }
    public string? UserApiKey { get; set; }
    public string? ModelId { get; set; }
    public bool UseWebSearch { get; set; } = true;
}
