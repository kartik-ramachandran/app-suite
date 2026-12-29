using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PromptStudio.Api.Data;
using PromptStudio.Api.Models;
using PromptStudio.Api.Services;
using System.Security.Claims;

namespace PromptStudio.Api.Controllers;

/// <summary>The prompt wizard: goals, personas, generation, refinement and dictation.</summary>
[Route("api/Prompts")]
public class PromptBuilderController : PromptControllerBase
{
    private readonly IAIService _aiService;

    public PromptBuilderController(
        PromptDbContext context,
        ILogger<PromptBuilderController> logger,
        IAIService aiService)
        : base(context, logger)
    {
        _aiService = aiService;
    }

    [HttpPost("generate-suggestions")]
    public async Task<ActionResult<GoalSuggestionsResult>> GenerateSuggestions([FromBody] GenerateSuggestionsRequest request)
    {
        try
        {
            var blocked = await CheckContentModeration(_aiService, request.Intent);
            if (blocked != null) return blocked;

            if (request.PersonaId.HasValue)
            {
                var persona = await FindUsablePersonaAsync(request.PersonaId.Value);
                if (persona != null)
                {
                    var personaGoals = await _aiService.GenerateGoalSuggestionsWithPersonaAsync(
                        request.Intent, request.Style ?? "", request.Category ?? "", persona.SystemPrompt, ct: HttpContext.RequestAborted);
                    return Ok(new GoalSuggestionsResult(personaGoals, request.Style ?? "professional"));
                }
            }

            if (!string.IsNullOrWhiteSpace(request.PersonaInstruction))
            {
                var personaGoals = await _aiService.GenerateGoalSuggestionsWithPersonaAsync(
                    request.Intent, request.Style ?? "", request.Category ?? "", request.PersonaInstruction, ct: HttpContext.RequestAborted);
                return Ok(new GoalSuggestionsResult(personaGoals, request.Style ?? "professional"));
            }

            var result = await _aiService.GenerateGoalSuggestionsAsync(request.Intent, request.Mode ?? "intent", ct: HttpContext.RequestAborted);
            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating goal suggestions");
            return StatusCode(500, new { error = "Failed to generate suggestions", message = ClientErrors.Message(ex, "Please try again in a moment.") });
        }
    }

    [HttpPost("suggest-personas")]
    public async Task<ActionResult<PersonaSuggestionResult>> SuggestPersonas([FromBody] PersonaSuggestionRequest request)
    {
        try
        {
            var blocked = await CheckContentModeration(_aiService, request.Intent);
            if (blocked != null) return blocked;

            var systemPrompt =
                "You are a prompt engineering strategist. Given a user's intent, suggest 4 to 6 useful AI working personas the user should choose from before goals are generated.\n" +
                "The personas must be specific to the intent, not generic. For example, customer support intents should include support-focused roles; coding intents should include engineering roles; legal, finance, education, sales, research, and operations intents should get domain-appropriate roles.\n" +
                "Return ONLY a JSON array. Each object must have exactly these fields:\n" +
                "[{\"id\":\"kebab-case-id\",\"title\":\"Role title\",\"category\":\"Short category\",\"description\":\"One sentence describing when to pick this persona\",\"systemPrompt\":\"A concise system prompt for this persona\"}]\n" +
                "Do not include markdown or commentary.";

            var userInput =
                $"Intent: {request.Intent}\n" +
                $"Style: {request.Style ?? "not specified"}\n" +
                $"Category: {request.Category ?? "not specified"}";

            var response = await _aiService.TestPromptAsync(new PromptTestRequest
            {
                PromptContent = systemPrompt,
                UserInput = userInput
            }, HttpContext.RequestAborted);

            var json = LlmJson.StripFence(response.Result);
            var personas = System.Text.Json.JsonSerializer.Deserialize<List<PromptPersonaSuggestion>>(
                json,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }
            ) ?? [];

            var cleaned = personas
                .Where(p => !string.IsNullOrWhiteSpace(p.Title) && !string.IsNullOrWhiteSpace(p.SystemPrompt))
                .Take(6)
                .Select((p, index) => p with
                {
                    Id = string.IsNullOrWhiteSpace(p.Id)
                        ? Slugify(p.Title)
                        : Slugify(p.Id),
                    Category = string.IsNullOrWhiteSpace(p.Category) ? "Custom" : p.Category.Trim(),
                    Description = string.IsNullOrWhiteSpace(p.Description) ? "Use this lens for the selected intent." : p.Description.Trim(),
                    SystemPrompt = p.SystemPrompt.Trim()
                })
                .ToList();

            if (cleaned.Count == 0)
                return Ok(new PersonaSuggestionResult([]));

            return Ok(new PersonaSuggestionResult(cleaned));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error suggesting personas");
            return StatusCode(500, new { error = "Failed to suggest personas", message = ClientErrors.Message(ex, "Please try again in a moment.") });
        }
    }

    [HttpPost("generate-prompt")]
    public async Task<ActionResult<string>> GeneratePrompt([FromBody] GeneratePromptRequest request)
    {
        try
        {
            var blocked = await CheckContentModeration(_aiService, request.Intent, request.AdditionalContext);
            if (blocked != null) return blocked;

            // Append language instruction to intent if non-English
            var langNames = new Dictionary<string, string>
            {
                ["es"] = "Spanish", ["fr"] = "French", ["de"] = "German",
                ["pt-BR"] = "Brazilian Portuguese", ["ar"] = "Arabic",
                ["hi"] = "Hindi", ["ja"] = "Japanese"
            };
            var intent = request.Intent;
            if (!string.IsNullOrWhiteSpace(request.Language) && request.Language != "en"
                && langNames.TryGetValue(request.Language, out var langName))
            {
                intent += $"\n\n[IMPORTANT: Generate the prompt content in {langName}]";
            }

            if (request.PersonaId.HasValue)
            {
                var persona = await FindUsablePersonaAsync(request.PersonaId.Value);
                if (persona != null)
                {
                    var prompt = await _aiService.GeneratePromptWithPersonaAsync(
                        intent, request.SelectedGoals, request.AdditionalContext,
                        persona.SystemPrompt, ct: HttpContext.RequestAborted);
                    return Ok(new { prompt });
                }
            }

            if (!string.IsNullOrWhiteSpace(request.PersonaInstruction))
            {
                var prompt = await _aiService.GeneratePromptWithPersonaAsync(
                    intent, request.SelectedGoals, request.AdditionalContext,
                    request.PersonaInstruction, ct: HttpContext.RequestAborted);
                return Ok(new { prompt });
            }

            var result = await _aiService.GeneratePromptFromGoalsAsync(
                intent, request.SelectedGoals, request.AdditionalContext, ct: HttpContext.RequestAborted);
            return Ok(new { prompt = result });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating prompt");
            return StatusCode(500, new { error = "Failed to generate prompt", message = ClientErrors.Message(ex, "Please try again in a moment.") });
        }
    }

    // Signed-in only (the anonymous free tools are gone), and a sane upload cap
    // instead of the global 100 MB: speech-to-text providers cap at ~25 MB anyway.
    [HttpPost("voice-to-text")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 25 * 1024 * 1024)]
    public async Task<ActionResult> VoiceToText(IFormFile audioFile)
    {
        try
        {
            if (audioFile == null || audioFile.Length == 0)
                return BadRequest(new { error = "No audio file provided" });

            using var stream = audioFile.OpenReadStream();
            var transcription = await _aiService.TranscribeAudioAsync(stream, audioFile.FileName, ct: HttpContext.RequestAborted);
            var refinedIntent = await _aiService.RefineTranscriptionToIntentAsync(transcription, ct: HttpContext.RequestAborted);

            return Ok(new { text = transcription, refinedIntent });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error transcribing audio");
            return StatusCode(500, new { error = "Failed to transcribe audio", message = ClientErrors.Message(ex, "Please try again in a moment.") });
        }
    }

    [HttpPost("generate-refinements")]
    public async Task<ActionResult<List<string>>> GenerateRefinements([FromBody] GenerateRefinementsRequest request)
    {
        try
        {
            var blocked = await CheckContentModeration(_aiService, request.CurrentPrompt);
            if (blocked != null) return blocked;

            var refinements = await _aiService.GenerateRefinementSuggestionsAsync(request.CurrentPrompt, ct: HttpContext.RequestAborted);
            return Ok(refinements);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating refinement suggestions");
            return StatusCode(500, new { error = "Failed to generate refinements", message = ClientErrors.Message(ex, "Please try again in a moment.") });
        }
    }

    [HttpPost("refine-prompt")]
    public async Task<ActionResult<string>> RefinePrompt([FromBody] RefinePromptRequest request)
    {
        try
        {
            var blocked = await CheckContentModeration(_aiService, request.CurrentPrompt, request.AdditionalContext);
            if (blocked != null) return blocked;

            if (request.PersonaId.HasValue)
            {
                var persona = await FindUsablePersonaAsync(request.PersonaId.Value);
                if (persona != null)
                {
                    // For refinement with persona, we could enhance the OpenAI service method
                    // For now, use the standard refinement
                    var refinedPrompt = await _aiService.RefinePromptAsync(
                        request.CurrentPrompt,
                        request.SelectedRefinements,
                        request.AdditionalContext, ct: HttpContext.RequestAborted);
                    return Ok(new { prompt = refinedPrompt });
                }
            }

            var result = await _aiService.RefinePromptAsync(
                string.IsNullOrWhiteSpace(request.PersonaInstruction)
                    ? request.CurrentPrompt
                    : $"Use this persona while refining:\n{request.PersonaInstruction}\n\nCurrent prompt:\n{request.CurrentPrompt}",
                request.SelectedRefinements,
                request.AdditionalContext, ct: HttpContext.RequestAborted);
            return Ok(new { prompt = result });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error refining prompt");
            return StatusCode(500, new { error = "Failed to refine prompt", message = ClientErrors.Message(ex, "Please try again in a moment.") });
        }
    }

    [HttpPost("quick-refine")]
    public async Task<ActionResult<string>> QuickRefine([FromBody] QuickRefineRequest request)
    {
        try
        {
            var blocked = await CheckContentModeration(_aiService, request.CurrentPrompt);
            if (blocked != null) return blocked;

            var refinedPrompt = await _aiService.QuickRefineAsync(
                request.CurrentPrompt,
                $"{request.RefinementType}: {request.Instruction}", ct: HttpContext.RequestAborted);
            return Ok(new { prompt = refinedPrompt });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying quick refinement");
            return StatusCode(500, new { error = "Failed to apply quick refinement", message = ClientErrors.Message(ex, "Please try again in a moment.") });
        }
    }

    private static string Slugify(string value)
    {
        var chars = value
            .Trim()
            .ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')
            .ToArray();
        var slug = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return string.IsNullOrWhiteSpace(slug) ? "persona" : slug;
    }
}
