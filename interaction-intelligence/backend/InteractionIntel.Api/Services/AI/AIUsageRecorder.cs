using System.Security.Claims;
using InteractionIntel.Api.Data;
using InteractionIntel.Api.Models;

namespace InteractionIntel.Api.Services;

/// <summary>One successful AI call, as reported by the provider.</summary>
public sealed record AIUsage(string Operation, string Provider, string Model, int TokensUsed, long LatencyMs);

public interface IAIUsageRecorder
{
    /// <summary>Record usage. Never throws: a lost usage row must not fail the user's request.</summary>
    Task RecordAsync(AIUsage usage);
}

/// <summary>
/// Writes provider-reported token usage to <see cref="PromptTrace"/> (Source
/// "ai"), the same table <see cref="ModelExecutionService"/> uses, so "what did
/// this cost" has one answer. Calls made outside a signed-in request (background
/// jobs) have no user to attribute them to and are only logged.
///
/// Uses its own DbContext: the caller's may hold unsaved changes that must not
/// be flushed as a side effect of recording usage.
/// </summary>
public sealed class AIUsageRecorder : IAIUsageRecorder
{
    private readonly IHttpContextAccessor _http;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<AIUsageRecorder> _logger;

    public AIUsageRecorder(IHttpContextAccessor http, IServiceScopeFactory scopes, ILogger<AIUsageRecorder> logger)
    {
        _http = http;
        _scopes = scopes;
        _logger = logger;
    }

    public async Task RecordAsync(AIUsage usage)
    {
        var userId = _http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogDebug("AI usage (no user): {Operation} {Provider}/{Model} {Tokens} tokens",
                usage.Operation, usage.Provider, usage.Model, usage.TokensUsed);
            return;
        }

        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PromptDbContext>();
            db.PromptTraces.Add(new PromptTrace
            {
                UserId = userId,
                PromptName = usage.Operation,
                Source = "ai",
                Model = Truncate(usage.Model, 100),
                Provider = Truncate(usage.Provider, 50),
                Status = "ok",
                TotalTokens = usage.TokensUsed,
                CostUsd = ModelPricing.Estimate(usage.Model, usage.TokensUsed),
                LatencyMs = usage.LatencyMs,
                CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record AI usage for {Operation}", usage.Operation);
        }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
