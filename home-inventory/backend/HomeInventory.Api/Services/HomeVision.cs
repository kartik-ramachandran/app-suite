using Microsoft.AspNetCore.Mvc;

namespace HomeInventory.Api.Services;

/// <summary>
/// One photo through the vision model, with the same answers everywhere:
/// 400 for a bad photo or an unreadable reply, 503 <c>{ error }</c> when no AI
/// provider is set up, 502 for any other failure (never the exception text).
/// Nothing is stored here.
/// </summary>
internal static class HomeVision
{
    public const string NoAiMessage = "AI isn't set up for this app, so photos can't be read. You can still fill the form in by hand. (Add a Claude, Azure OpenAI, OpenAI or Ollama key in Atrium's settings.)";

    public static async Task<IActionResult> RunAsync<T>(ControllerBase c, AzureVisionService vision, ILogger logger, string? imageData,
        string systemPrompt, string userPrompt, Func<string, T> parse, int maxTokens = 900)
    {
        if (string.IsNullOrWhiteSpace(imageData) || !HomeInput.IsDataImage(imageData))
            return c.BadRequest(new { message = "Add a photo first." });
        if (imageData.Length > HomeInput.MaxImageChars)
            return c.BadRequest(new { message = "That photo is too large. Try a smaller one." });
        if (!vision.IsAvailable)
        {
            // Expected when no key is configured: not an error, so not logged as one.
            logger.LogInformation("Photo analysis skipped: no AI provider configured");
            return c.StatusCode(503, new { error = NoAiMessage });
        }

        string raw;
        try
        {
            raw = await vision.AnalyzeAsync(imageData, systemPrompt, userPrompt, maxTokens, c.HttpContext.RequestAborted);
        }
        catch (OperationCanceledException) { throw; }
        catch (UserFacingException ex) { return c.BadRequest(new { message = ex.Message }); }
        catch (FormatException) { return c.BadRequest(new { message = "That photo couldn't be read." }); }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Photo analysis failed");
            return c.StatusCode(502, new { message = "The AI model couldn't read that photo. Try again." });
        }

        try { return c.Ok(parse(raw)); }
        catch (UserFacingException ex) { return c.BadRequest(new { message = ex.Message }); }
    }
}
