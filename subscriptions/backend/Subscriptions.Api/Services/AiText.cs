using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using OpenAI.Chat;
using Subscriptions.Api.Data;

namespace Subscriptions.Api.Services;

/// <summary>No AI provider is configured. Controllers answer 503 with this message.</summary>
public sealed class AiUnavailableException : UserFacingException
{
    public AiUnavailableException() : base("AI isn't set up. Add an AI provider (Claude, Azure OpenAI, OpenAI or Ollama) in Atrium's settings to use this.") { }
}

/// <summary>
/// The app's one text-completion call, on whichever provider <see cref="AiChatClients"/>
/// picks (Claude, Azure OpenAI, OpenAI or Ollama, as Atrium passes them).
/// Every successful call is recorded in PromptTraces (tokens, model, provider)
/// so Atrium's AI Usage app can count it. A failed call is logged and surfaces
/// as a generic message: provider errors never reach the client.
/// </summary>
public sealed class AiText
{
    private readonly IConfiguration _config;
    private readonly AppDbContext _db;
    private readonly ILogger<AiText> _logger;

    public AiText(IConfiguration config, AppDbContext db, ILogger<AiText> logger)
    { _config = config; _db = db; _logger = logger; }

    public bool IsAvailable => AiChatClients.IsConfigured(_config);

    public async Task<string> CompleteAsync(string userId, string operation, string systemPrompt, string userPrompt, int maxTokens, CancellationToken ct)
    {
        if (!IsAvailable) throw new AiUnavailableException();
        var provider = AiChatClients.Active(_config) ?? "unknown";
        var deployment = _config["AzureOpenAI:DeploymentName"] ?? "gpt-4o";
        var client = AiChatClients.Create(_config, provider == "Azure" ? deployment : null, openAiModel: "gpt-4o-mini");
        var watch = Stopwatch.StartNew();
        ChatCompletion completion;
        try
        {
            var result = await client.CompleteChatAsync(
                new ChatMessage[] { new SystemChatMessage(systemPrompt), new UserChatMessage(userPrompt) },
                AzureChatOptions.For(provider == "Azure" ? deployment : null, maxOutputTokens: maxTokens), ct);
            completion = result.Value;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "AI call {Operation} on {Provider} failed", operation, provider);
            throw new UserFacingException("The AI provider didn't answer. Try again in a minute.", ex);
        }
        watch.Stop();
        await RecordAsync(userId, operation, provider, completion, watch.ElapsedMilliseconds);
        return string.Join("", completion.Content.Where(p => p.Kind == ChatMessageContentPartKind.Text).Select(p => p.Text));
    }

    private async Task RecordAsync(string userId, string operation, string provider, ChatCompletion c, long latencyMs)
    {
        try
        {
            var input = c.Usage?.InputTokenCount ?? 0;
            var output = c.Usage?.OutputTokenCount ?? 0;
            var total = c.Usage?.TotalTokenCount ?? input + output;
            var model = c.Model ?? "";
            if (model.Length > 100) model = model[..100];
            var now = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffffff");
            await _db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO ""PromptTraces"" (""Id"", ""UserId"", ""PromptName"", ""Source"", ""Model"", ""Provider"", ""Status"",
                    ""InputTokens"", ""OutputTokens"", ""TotalTokens"", ""LatencyMs"", ""CreatedAt"")
                VALUES ({Guid.NewGuid().ToString()}, {userId}, {operation}, {"ai"}, {model}, {provider}, {"ok"}, {input}, {output}, {total}, {latencyMs}, {now})");
        }
        catch (Exception ex)
        {
            // A lost usage row must not fail the user's request.
            _logger.LogWarning(ex, "Could not record AI usage for {Operation}", operation);
        }
    }

    /// <summary>The table AI calls are recorded in, the same shape as the other Atrium apps' PromptTraces.</summary>
    public const string UsageTableSql = @"CREATE TABLE IF NOT EXISTS ""PromptTraces"" (""Id"" TEXT NOT NULL PRIMARY KEY, ""UserId"" TEXT NOT NULL, ""PromptName"" TEXT NOT NULL DEFAULT '',
        ""Source"" TEXT NOT NULL DEFAULT 'ai', ""Model"" TEXT NOT NULL DEFAULT '', ""Provider"" TEXT NULL, ""Status"" TEXT NOT NULL DEFAULT 'ok',
        ""InputTokens"" INTEGER NOT NULL DEFAULT 0, ""OutputTokens"" INTEGER NOT NULL DEFAULT 0, ""TotalTokens"" INTEGER NOT NULL DEFAULT 0,
        ""LatencyMs"" INTEGER NOT NULL DEFAULT 0, ""CreatedAt"" TEXT NOT NULL)";
}
