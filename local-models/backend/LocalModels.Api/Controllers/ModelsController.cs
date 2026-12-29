using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using LocalModels.Api.Ollama;
using LocalModels.Api.Services;

namespace LocalModels.Api.Controllers;

/// <summary>The local Ollama: status, installed models, pull, delete, try, and the model for all apps.</summary>
[ApiController]
[Route("api/models")]
[Authorize]
public sealed class ModelsController : ControllerBase
{
    private readonly OllamaSettings _settings;
    private readonly OllamaAdminClient _ollama;
    private readonly DefaultModelFile _default;
    private readonly ILogger<ModelsController> _logger;

    public ModelsController(OllamaSettings settings, OllamaAdminClient ollama, DefaultModelFile defaultModel, ILogger<ModelsController> logger)
    {
        _settings = settings;
        _ollama = ollama;
        _default = defaultModel;
        _logger = logger;
    }

    private const string Unreachable = "Ollama didn't answer. Check that it is running (ollama.com).";

    private static bool IsUnreachable(Exception ex) => ex is HttpRequestException or TaskCanceledException or JsonException;

    private IActionResult? AddressProblem() =>
        _settings.Problem is { } p ? BadRequest(new { error = p }) : null;

    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        string? version = null;
        string? error = _settings.Problem;
        if (error == null)
        {
            try { version = await _ollama.VersionAsync(ct); }
            catch (Exception ex) when (IsUnreachable(ex))
            {
                error = Unreachable;
                _logger.LogDebug(ex, "Ollama status check failed");
            }
        }
        var chosen = _default.Read();
        return Ok(new
        {
            baseUrl = _settings.BaseUrl,
            reachable = version != null,
            version,
            error,
            appsUseOllama = _settings.AppsUseOllama,
            appsModel = _settings.AppsModel,
            chosenDefault = chosen?.Model,
            chosenAt = chosen?.SavedAt,
            // Atrium hasn't passed the chosen model to the apps yet (it reads it when it next starts them).
            chosenPending = chosen != null && (!_settings.AppsUseOllama || !SameModel(chosen.Model, _settings.AppsModel)),
        });
    }

    private static bool SameModel(string a, string? b) =>
        b != null && (a == b || a == b + ":latest" || a + ":latest" == b);

    [HttpGet("installed")]
    public async Task<IActionResult> Installed(CancellationToken ct)
    {
        if (AddressProblem() is { } bad) return bad;
        try { return Ok(await _ollama.InstalledAsync(ct)); }
        catch (Exception ex) when (IsUnreachable(ex))
        {
            _logger.LogWarning(ex, "Listing Ollama models failed");
            return StatusCode(502, new { error = Unreachable });
        }
    }

    public sealed record PullRequest(string? Name);

    /// <summary>Pull a model, relaying Ollama's progress as server-sent events. Closing the request cancels the pull.</summary>
    [HttpPost("pull")]
    [EnableRateLimiting("model-pull")]
    public async Task Pull([FromBody] PullRequest req, CancellationToken ct)
    {
        if (AddressProblem() is { } bad) { await bad.ExecuteResultAsync(ControllerContext); return; }
        var name = req.Name?.Trim();
        if (!OllamaSettings.ValidModel(name))
        {
            await BadRequest(new { error = "Enter a model name such as llama3.2 or qwen2.5:7b." }).ExecuteResultAsync(ControllerContext);
            return;
        }

        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";
        _logger.LogInformation("Pulling Ollama model {Model}", name);
        try
        {
            await foreach (var line in _ollama.PullAsync(name!, ct))
            {
                await Response.WriteAsync("data: " + line + "\n\n", ct);
                await Response.Body.FlushAsync(ct);
            }
            await Response.WriteAsync("event: done\ndata: {}\n\n", ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _logger.LogInformation("Pull of {Model} cancelled", name);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Pulling {Model} failed", name);
            if (!Response.HasStarted) { Response.StatusCode = 502; }
            await Response.WriteAsync("data: " + JsonSerializer.Serialize(new { error = Unreachable }) + "\n\n", CancellationToken.None);
        }
    }

    [HttpDelete("installed")]
    public async Task<IActionResult> Delete([FromQuery] string? name, CancellationToken ct)
    {
        if (AddressProblem() is { } bad) return bad;
        if (!OllamaSettings.ValidModel(name)) return BadRequest(new { error = "That isn't a model name." });
        try
        {
            if (!await _ollama.DeleteAsync(name!, ct)) return NotFound(new { error = "That model isn't installed." });
        }
        catch (UserFacingException ex) { return BadRequest(new { error = ex.Message }); }
        catch (Exception ex) when (IsUnreachable(ex))
        {
            _logger.LogWarning(ex, "Deleting {Model} failed", name);
            return StatusCode(502, new { error = Unreachable });
        }
        _logger.LogWarning("Ollama model {Model} deleted", name);
        // The model for all apps can't be one that is gone.
        if (_default.Read() is { } chosen && SameModel(chosen.Model, name)) _default.Clear();
        return Ok(new { deleted = name });
    }

    public sealed record TryRequest(string? Model, string? Prompt);

    [HttpPost("try")]
    [EnableRateLimiting("model-try")]
    public async Task<IActionResult> Try([FromBody] TryRequest req, CancellationToken ct)
    {
        if (AddressProblem() is { } bad) return bad;
        if (!OllamaSettings.ValidModel(req.Model)) return BadRequest(new { error = "Choose an installed model." });
        var prompt = string.IsNullOrWhiteSpace(req.Prompt) ? "Say hello in one short sentence." : req.Prompt.Trim();
        if (prompt.Length > 2000) return BadRequest(new { error = "Keep the test prompt under 2,000 characters." });
        try { return Ok(await _ollama.TryAsync(req.Model!, prompt, ct)); }
        catch (UserFacingException ex) { return BadRequest(new { error = ex.Message }); }
        catch (Exception ex) when (IsUnreachable(ex))
        {
            _logger.LogWarning(ex, "Trying {Model} failed", req.Model);
            return StatusCode(502, new { error = "Ollama didn't answer in time." });
        }
    }

    public sealed record DefaultRequest(string? Model);

    /// <summary>"Use for all apps": record the chosen installed model for Atrium to give every app.</summary>
    [HttpPut("default")]
    public async Task<IActionResult> SetDefault([FromBody] DefaultRequest req, CancellationToken ct)
    {
        if (AddressProblem() is { } bad) return bad;
        var model = req.Model?.Trim();
        if (!OllamaSettings.ValidModel(model)) return BadRequest(new { error = "Choose an installed model." });
        List<InstalledModel> installed;
        try { installed = await _ollama.InstalledAsync(ct); }
        catch (Exception ex) when (IsUnreachable(ex))
        {
            _logger.LogWarning(ex, "Use for all apps: Ollama unreachable");
            return StatusCode(502, new { error = Unreachable });
        }
        if (!installed.Any(m => SameModel(m.Name, model))) return BadRequest(new { error = $"{model} isn't installed. Pull it first." });
        _default.Write(model!, _settings.BaseUrl);
        _logger.LogWarning("Model for all apps set to {Model}", model);
        return await Status(ct);
    }

    [HttpDelete("default")]
    public async Task<IActionResult> ClearDefault(CancellationToken ct)
    {
        _default.Clear();
        return await Status(ct);
    }
}
