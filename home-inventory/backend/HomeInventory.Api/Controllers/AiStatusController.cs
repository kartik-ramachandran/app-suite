using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using HomeInventory.Api.Services;

namespace HomeInventory.Api.Controllers;

/// <summary>Whether an AI provider is set up, so the screens can say so before a photo is sent.</summary>
[Authorize]
[ApiController]
[Route("api/ai")]
public sealed class AiStatusController : ControllerBase
{
    private readonly AzureVisionService _vision;
    public AiStatusController(AzureVisionService vision) => _vision = vision;

    [HttpGet("status")]
    public IActionResult Status() => Ok(new { available = _vision.IsAvailable, message = _vision.IsAvailable ? null : HomeVision.NoAiMessage });
}
