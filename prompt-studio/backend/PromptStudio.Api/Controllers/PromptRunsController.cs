using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PromptStudio.Api.Data;
using PromptStudio.Api.Models;
using PromptStudio.Api.Services;
using System.Security.Claims;

namespace PromptStudio.Api.Controllers;

/// <summary>Running prompts: models and pricing, test, run, compare, output schemas and linting.</summary>
[Route("api/Prompts")]
public class PromptRunsController : PromptControllerBase
{
    private readonly IAIService _aiService;
    private readonly AIServiceManager _aiServiceManager;
    private readonly ModelExecutionService _exec;
    private readonly JsonSchemaValidator _schemaValidator;
    private readonly PromptLinter _linter;

    public PromptRunsController(
        PromptDbContext context,
        ILogger<PromptRunsController> logger,
        IAIService aiService,
        AIServiceManager aiServiceManager,
        ModelExecutionService exec,
        JsonSchemaValidator schemaValidator,
        PromptLinter linter)
        : base(context, logger)
    {
        _aiService = aiService;
        _aiServiceManager = aiServiceManager;
        _exec = exec;
        _schemaValidator = schemaValidator;
        _linter = linter;
    }

    [HttpGet("models")]
    [AllowAnonymous]
    public IActionResult GetAvailableModels()
    {
        var models = _aiServiceManager.GetProviderStatuses()
            .Where(p => p.IsAvailable)
            .SelectMany(p => p.SupportedModels.Select(m => new { provider = p.Name, model = m }))
            .ToList();
        return Ok(models);
    }

    [HttpPost("test")]
    public async Task<ActionResult<PromptTestResponse>> TestPrompt([FromBody] PromptTestRequest request)
    {
        try
        {
            var blocked = await CheckContentModeration(_aiService, request.PromptContent, request.UserInput);
            if (blocked != null) return blocked;

            // No model asked for and no schema to honour: keep the original
            // path, which lets the provider chain pick and costs nothing extra.
            if (string.IsNullOrWhiteSpace(request.Model) && string.IsNullOrWhiteSpace(request.OutputSchema))
            {
                var plain = await _aiService.TestPromptAsync(request, HttpContext.RequestAborted);
                return Ok(plain);
            }

            var chain = new List<string>();
            if (!string.IsNullOrWhiteSpace(request.Model)) chain.Add(request.Model!);

            var outcome = await _exec.RunWithFallbackAsync(
                request.PromptContent, request.UserInput, chain, request.ContextDocuments);

            if (outcome.Error != null)
                return StatusCode(502, new { error = "The model could not be reached.", message = outcome.Error });

            var response = new PromptTestResponse
            {
                Result = outcome.Output ?? string.Empty,
                Model = outcome.Model,
                TokensUsed = outcome.TokensUsed,
                EstimatedCostUsd = outcome.CostUsd,
                LatencyMs = outcome.LatencyMs,
                FellBackFrom = outcome.FellBackFrom
            };

            if (!string.IsNullOrWhiteSpace(request.OutputSchema))
            {
                var validation = _schemaValidator.Validate(outcome.Output, request.OutputSchema);
                response.SchemaValid = validation.IsValid;
                response.SchemaErrors = validation.Errors;
            }

            await _exec.RecordTraceAsync(GetCurrentUserId(), null, "Prompt test", "ui", outcome, request.UserInput);

            return Ok(response);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error testing prompt");
            return StatusCode(500, new { error = "Failed to test prompt", message = ClientErrors.Message(ex, "Please try again in a moment.") });
        }
    }

    // POST /api/prompts/{id}/run - execute a saved prompt honouring its own settings
    //
    // This is the endpoint that makes PreferredModel, fallback chains and
    // EnforceSchema mean something. /test is a scratchpad; this is the prompt
    // running the way its author configured it.
    [HttpPost("{id}/run")]
    public async Task<ActionResult> RunPrompt(string id, [FromBody] RunPromptRequest request)
    {
        var userId = GetCurrentUserId();
        var prompt = await _context.Prompts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId);
        if (prompt == null) return NotFound();

        var blocked = await CheckContentModeration(_aiService, request.UserInput);
        if (blocked != null) return blocked;

        var chain = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.ModelOverride)) chain.Add(request.ModelOverride!);
        else if (!string.IsNullOrWhiteSpace(prompt.PreferredModel)) chain.Add(prompt.PreferredModel!);
        chain.AddRange(SafeList(prompt.FallbackModelsJson).Where(m => !chain.Contains(m)));

        var outcome = await _exec.RunWithFallbackAsync(prompt.Content, request.UserInput, chain);

        await _exec.RecordTraceAsync(userId, prompt.Id, prompt.Name, "ui", outcome, request.UserInput);

        if (outcome.Error != null)
            return StatusCode(502, new { error = "Every model in the chain failed.", message = outcome.Error });

        SchemaValidationResult? validation = null;
        if (!string.IsNullOrWhiteSpace(prompt.OutputSchema))
        {
            validation = _schemaValidator.Validate(outcome.Output, prompt.OutputSchema);

            // EnforceSchema means the caller would rather have an error than a
            // response in the wrong shape — usually because something
            // downstream is about to parse it.
            if (prompt.EnforceSchema && !validation.IsValid)
                return UnprocessableEntity(new
                {
                    error = "The response did not match the required output schema.",
                    schemaErrors = validation.Errors,
                    rawOutput = outcome.Output
                });
        }

        return Ok(new
        {
            result = outcome.Output,
            model = outcome.Model,
            provider = outcome.Provider,
            tokensUsed = outcome.TokensUsed,
            estimatedCostUsd = outcome.CostUsd,
            latencyMs = outcome.LatencyMs,
            fellBackFrom = outcome.FellBackFrom,
            schemaValid = validation?.IsValid,
            schemaErrors = validation?.Errors
        });
    }

    // POST /api/prompts/compare - Multi-model comparison
    //
    // Routes every model through AIServiceManager rather than a raw OpenAI
    // client, so Bedrock, Azure and Ollama models are comparable against OpenAI
    // ones instead of erroring out. Prices come from the shared table so the
    // grid and the cost dashboard can never disagree.
    [HttpPost("compare")]
    public async Task<ActionResult<ComparePromptsResponse>> ComparePrompts([FromBody] ComparePromptsRequest request)
    {
        try
        {
            var blocked = await CheckContentModeration(_aiService, request.PromptContent, request.UserInput);
            if (blocked != null) return blocked;

            if (request.Models == null || request.Models.Count == 0)
                return BadRequest(new { error = "At least one model must be selected." });

            if (request.Models.Count > 6)
                return BadRequest(new { error = "Compare at most 6 models at a time." });

            var userId = GetCurrentUserId();

            var tasks = request.Models.Distinct().Select(model =>
                _exec.RunAsync(request.PromptContent, request.UserInput, model, request.ContextDocuments));

            var outcomes = await Task.WhenAll(tasks);

            // Grading is opt-in: it doubles the calls, and a raw side-by-side is
            // often all the user wants.
            var scores = new Dictionary<string, int?>();
            if (request.ScoreOutputs)
            {
                var criteria = string.IsNullOrWhiteSpace(request.ScoringCriteria)
                    ? "Accuracy, relevance to the input, coherence, and adherence to any instructions in the system prompt."
                    : request.ScoringCriteria!;

                foreach (var o in outcomes.Where(o => o.Error == null && !string.IsNullOrWhiteSpace(o.Output)))
                    scores[o.Model] = await _exec.ScoreOutputAsync(o.Output!, criteria);
            }

            foreach (var o in outcomes)
            {
                await _exec.RecordTraceAsync(
                    userId, request.PromptId, request.PromptName ?? "Model comparison",
                    "compare", o, request.UserInput);
            }

            var results = outcomes.Select(o => new ModelComparisonResult
            {
                Model = o.Model,
                Result = o.Output,
                Error = o.Error,
                TokensUsed = o.TokensUsed,
                LatencyMs = o.LatencyMs,
                EstimatedCostUsd = o.CostUsd,
                CostIsEstimate = !o.CostIsKnown,
                Provider = o.Provider,
                Score = scores.GetValueOrDefault(o.Model)
            }).ToList();

            var response = new ComparePromptsResponse { Results = results };

            // The recommendation is the whole point of the grid: cheapest thing
            // that was actually good enough, not simply the cheapest.
            var eligible = results.Where(r => r.Error == null).ToList();
            if (eligible.Count > 0)
            {
                var scored = eligible.Where(r => r.Score.HasValue).ToList();
                if (scored.Count > 0)
                {
                    var best = scored.Max(r => r.Score!.Value);
                    var threshold = Math.Max(1, best - 1);
                    response.RecommendedModel = scored
                        .Where(r => r.Score >= threshold)
                        .OrderBy(r => r.EstimatedCostUsd)
                        .ThenBy(r => r.LatencyMs)
                        .First().Model;
                    response.RecommendationReason =
                        $"Cheapest model scoring within 1 point of the best ({best}/10).";
                }
                else
                {
                    response.RecommendedModel = eligible.OrderBy(r => r.EstimatedCostUsd).ThenBy(r => r.LatencyMs).First().Model;
                    response.RecommendationReason = "Cheapest model that answered. Enable scoring to weigh quality too.";
                }
            }

            return Ok(response);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error comparing prompts");
            return StatusCode(500, new { error = "Failed to compare prompts", message = ClientErrors.Message(ex, "Please try again in a moment.") });
        }
    }

    // GET /api/prompts/models/pricing - the price table behind every cost figure
    [HttpGet("models/pricing")]
    [AllowAnonymous]
    public ActionResult GetModelPricing()
    {
        var rows = ModelPricing.All.Select(kv => new
        {
            model = kv.Key,
            provider = kv.Value.Provider,
            inputPerMillion = kv.Value.InputPerMillion,
            outputPerMillion = kv.Value.OutputPerMillion
        }).OrderBy(r => r.provider).ThenBy(r => r.inputPerMillion);

        return Ok(new { models = rows });
    }

    // PUT /api/prompts/{id}/model-settings - persist the winner of a comparison
    [HttpPut("{id}/model-settings")]
    public async Task<ActionResult> UpdateModelSettings(string id, [FromBody] UpdateModelSettingsRequest request)
    {
        var userId = GetCurrentUserId();
        var prompt = await _context.Prompts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId);
        if (prompt == null) return NotFound();

        prompt.PreferredModel = request.PreferredModel;
        prompt.CostOptimalRouting = request.CostOptimalRouting;
        prompt.RoutingMinScore = Math.Clamp(request.RoutingMinScore, 1, 10);

        if (request.FallbackModels != null)
            prompt.FallbackModelsJson = System.Text.Json.JsonSerializer.Serialize(request.FallbackModels);

        prompt.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        await LogPromptAuditAsync(prompt.Id, userId, "model-settings-changed",
            new { prompt.PreferredModel, prompt.CostOptimalRouting, prompt.RoutingMinScore });

        return Ok(new
        {
            prompt.Id,
            prompt.PreferredModel,
            prompt.CostOptimalRouting,
            prompt.RoutingMinScore,
            fallbackModels = SafeList(prompt.FallbackModelsJson)
        });
    }

    // PUT /api/prompts/{id}/schema - structured output contract
    [HttpPut("{id}/schema")]
    public async Task<ActionResult> UpdateSchema(string id, [FromBody] UpdateSchemaRequest request)
    {
        var userId = GetCurrentUserId();
        var prompt = await _context.Prompts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId);
        if (prompt == null) return NotFound();

        // Reject a schema that is not itself valid JSON now, rather than
        // silently failing every execution later.
        if (!string.IsNullOrWhiteSpace(request.OutputSchema))
        {
            try { using var _ = System.Text.Json.JsonDocument.Parse(request.OutputSchema); }
            catch (Exception ex) { return BadRequest(new { error = "The schema is not valid JSON.", message = ClientErrors.Message(ex, "Please try again in a moment.") }); }
        }

        prompt.OutputSchema = string.IsNullOrWhiteSpace(request.OutputSchema) ? null : request.OutputSchema;
        prompt.EnforceSchema = request.EnforceSchema && prompt.OutputSchema != null;
        prompt.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new { prompt.Id, prompt.OutputSchema, prompt.EnforceSchema });
    }

    // POST /api/prompts/validate-schema - check output against a schema without saving
    [HttpPost("validate-schema")]
    public ActionResult ValidateSchema([FromBody] ValidateSchemaRequest request)
    {
        var result = _schemaValidator.Validate(request.Output, request.Schema);
        return Ok(new
        {
            isValid = result.IsValid,
            errors = result.Errors,
            extractedJson = JsonSchemaValidator.ExtractJson(request.Output)
        });
    }

    // POST /api/prompts/lint - static analysis before you spend a token running it
    [HttpPost("lint")]
    public async Task<ActionResult> LintPrompt([FromBody] LintPromptRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Content))
            return BadRequest(new { error = "Nothing to lint." });

        var report = request.UseAi
            ? await _linter.LintWithAiAsync(request.Content, request.Variables)
            : _linter.Lint(request.Content, request.Variables);

        return Ok(new
        {
            score = report.Score,
            hasErrors = report.HasErrors,
            findings = report.Findings.Select(f => new
            {
                severity = f.Severity,
                rule = f.Rule,
                message = f.Message,
                suggestion = f.Suggestion
            })
        });
    }

    private static List<string> SafeList(string json)
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<List<string>>(json) ?? []; }
        catch { return []; }
    }
}
