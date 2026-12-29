using System.Diagnostics;
using System.Runtime.CompilerServices;
using InteractionIntel.Api.Models;

namespace InteractionIntel.Api.Services;

/// <summary>
/// Fronts every configured AI provider with one <see cref="IAIService"/>.
///
/// Providers are tried in priority order (AI:PreferredProvider first, then
/// Azure OpenAI, OpenAI, Amazon Bedrock, Ollama). A provider that throws is
/// skipped and the next one tried — for streams and tool loops only until the
/// first token / first step has been produced, because after that the caller
/// has already shown output and a silent switch would splice two answers.
///
/// When nothing can serve the request an <see cref="AIProviderUnavailableException"/>
/// is thrown. (This used to return canned text — "Create clear and specific
/// instructions", the prompt echoed back — so an outage looked like success.)
///
/// Token usage reported by the providers is recorded here, once, through
/// <see cref="IAIUsageRecorder"/>.
/// </summary>
public class AIServiceManager : IAIService
{
    private readonly List<IAIService> _providers;
    private readonly ILogger<AIServiceManager> _logger;
    private readonly IAIUsageRecorder? _usage;

    public bool IsAvailable => _providers.Any(p => p.IsAvailable);
    public string ProviderName => "AI Service Manager";
    public List<string> SupportedModels => _providers.Where(p => p.IsAvailable).SelectMany(p => p.SupportedModels).Distinct().ToList();
    public bool SupportsVision => _providers.Any(p => p.IsAvailable && p.SupportsVision);

    /// <summary>The providers in the order they are tried.</summary>
    public IReadOnlyList<IAIService> Providers => _providers;

    public AIServiceManager(
        IEnumerable<IAIService> providers,
        ILogger<AIServiceManager> logger,
        IConfiguration configuration,
        IAIUsageRecorder? usage = null)
    {
        _logger = logger;
        _usage = usage;
        var preferred = configuration["AI:PreferredProvider"];
        // "Azure" is accepted as a short name for the AzureOpenAI provider.
        if (string.Equals(preferred, "Azure", StringComparison.OrdinalIgnoreCase)) preferred = "AzureOpenAI";
        _providers = providers.OrderBy(p => Priority(p, preferred)).ToList();
        _logger.LogDebug("AI providers: {Providers}", string.Join(", ", _providers.Select(p => p.ProviderName)));
    }

    private static int Priority(IAIService provider, string? preferred)
    {
        if (!string.IsNullOrEmpty(preferred) && provider.ProviderName.Equals(preferred, StringComparison.OrdinalIgnoreCase))
            return 0;
        return provider.ProviderName switch
        {
            "Claude" => 1,
            "AzureOpenAI" => 2,
            "OpenAI" => 3,
            "AmazonBedrock" => 4,
            "Ollama" => 5,
            _ => 99,
        };
    }

    /// <summary>Available providers, with one that lists <paramref name="model"/> moved to the front.</summary>
    private List<IAIService> Candidates(string? model = null, Func<IAIService, bool>? filter = null)
    {
        var list = _providers.Where(p => p.IsAvailable && (filter == null || filter(p))).ToList();
        if (!string.IsNullOrEmpty(model))
        {
            var owner = list.FirstOrDefault(p => p.SupportedModels.Contains(model));
            if (owner != null) { list.Remove(owner); list.Insert(0, owner); }
        }
        return list;
    }

    /// <summary>Only forward a model override to a provider that actually has it.</summary>
    private static string? ModelFor(IAIService provider, string? model) =>
        model != null && provider.SupportedModels.Contains(model) ? model : null;

    /// <summary>
    /// For streams and prompt tests: when some provider lists the model, only
    /// that one is given it (the others use their default); when none does,
    /// the id is passed through as before (e.g. an Ollama tag or a deployment
    /// name the provider resolves itself).
    /// </summary>
    private static string? PassThroughModel(IAIService provider, string? model, List<IAIService> candidates) =>
        model == null ? null
        : candidates.Any(c => c.SupportedModels.Contains(model)) ? ModelFor(provider, model)
        : model;

    private static bool IsCallerCancellation(Exception ex, CancellationToken ct) =>
        ex is OperationCanceledException && ct.IsCancellationRequested;

    private AIProviderUnavailableException Unavailable(string operation, Dictionary<string, string> failures, Exception? last)
    {
        if (failures.Count == 0)
            return AIProviderUnavailableException.NoneConfigured();
        _logger.LogError(last, "{Operation}: every AI provider failed ({Providers})", operation, string.Join(", ", failures.Keys));
        return new AIProviderUnavailableException(
            "The AI service is temporarily unavailable. Please try again in a moment.", last) { Failures = failures };
    }

    /// <summary>Try each candidate in turn until one succeeds.</summary>
    private async Task<T> FailoverAsync<T>(string operation, List<IAIService> candidates, Func<IAIService, Task<T>> call, CancellationToken ct)
    {
        var failures = new Dictionary<string, string>();
        Exception? last = null;
        foreach (var provider in candidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return await call(provider);
            }
            catch (Exception ex) when (!IsCallerCancellation(ex, ct) && ex is not NotSupportedException)
            {
                last = ex;
                failures[provider.ProviderName] = ex.Message;
                _logger.LogWarning(ex, "{Operation} failed on {Provider}; trying the next provider", operation, provider.ProviderName);
            }
            catch (NotSupportedException ex)
            {
                // The provider can't do this at all (e.g. audio on Bedrock): not an outage.
                last = ex;
                _logger.LogDebug("{Operation} is not supported by {Provider}", operation, provider.ProviderName);
            }
        }
        if (failures.Count == 0 && last is NotSupportedException)
            throw new AIProviderUnavailableException($"No configured AI provider supports this ({operation}).", last);
        throw Unavailable(operation, failures, last);
    }

    private Task Record(string operation, string provider, string? model, int tokens, long latencyMs) =>
        _usage == null || tokens <= 0
            ? Task.CompletedTask
            : _usage.RecordAsync(new AIUsage(operation, provider, model ?? string.Empty, tokens, latencyMs));

    // ── Core calls ──────────────────────────────────────────────────────────

    public async Task<PromptTestResponse> TestPromptAsync(PromptTestRequest request, CancellationToken ct = default)
    {
        var requestedModel = request.Model;
        var candidates = Candidates(requestedModel);
        return await FailoverAsync("TestPrompt", candidates, async provider =>
        {
            var sw = Stopwatch.StartNew();
            var forProvider = PassThroughModel(provider, requestedModel, candidates);
            var attempt = forProvider == requestedModel ? request : Clone(request, forProvider);
            var result = await provider.TestPromptAsync(attempt, ct);
            await Record("TestPrompt", provider.ProviderName, result.Model, result.TokensUsed, sw.ElapsedMilliseconds);
            return result;
        }, ct);
    }

    private static PromptTestRequest Clone(PromptTestRequest r, string? model) => new()
    {
        PromptContent = r.PromptContent,
        UserInput = r.UserInput,
        ContextDocuments = r.ContextDocuments,
        OutputSchema = r.OutputSchema,
        Model = model,
    };

    public async IAsyncEnumerable<string> StreamExecuteAsync(
        string systemPrompt,
        List<ConversationMessage> messages,
        string? modelOverride,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var candidates = Candidates(modelOverride);
        await foreach (var token in StreamWithFailoverAsync("Stream", candidates,
                           p => p.StreamExecuteAsync(systemPrompt, messages, PassThroughModel(p, modelOverride, candidates), ct), ct))
            yield return token;
    }

    public Task<AiChatResult> CompleteChatAsync(IReadOnlyList<AiMessage> messages, AiChatOptions? options = null, CancellationToken ct = default)
    {
        var vision = messages.Any(m => m.HasImages);
        var candidates = Candidates(options?.Model, vision ? p => p.SupportsVision : null);
        if (candidates.Count == 0 && vision && IsAvailable) throw AIProviderUnavailableException.NoVision();

        return FailoverAsync("Chat", candidates, async provider =>
        {
            var sw = Stopwatch.StartNew();
            var result = await provider.CompleteChatAsync(messages, options is null ? null : options with { Model = ModelFor(provider, options.Model) }, ct);
            await Record("Chat", provider.ProviderName, result.Model, result.TokensUsed, sw.ElapsedMilliseconds);
            return result;
        }, ct);
    }

    public IAsyncEnumerable<string> StreamChatAsync(IReadOnlyList<AiMessage> messages, AiChatOptions? options = null, CancellationToken ct = default)
    {
        var vision = messages.Any(m => m.HasImages);
        var candidates = Candidates(options?.Model, vision ? p => p.SupportsVision : null);
        if (candidates.Count == 0 && vision && IsAvailable) throw AIProviderUnavailableException.NoVision();

        return StreamWithFailoverAsync("StreamChat", candidates,
            p => p.StreamChatAsync(messages, options is null ? null : options with { Model = ModelFor(p, options.Model) }, ct), ct);
    }

    /// <summary>
    /// Stream from the first provider that produces a first token. Failures
    /// before that move on to the next provider; failures after it propagate
    /// (the caller has already shown partial output).
    /// </summary>
    private async IAsyncEnumerable<string> StreamWithFailoverAsync(
        string operation,
        List<IAIService> candidates,
        Func<IAIService, IAsyncEnumerable<string>> open,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var failures = new Dictionary<string, string>();
        Exception? last = null;

        foreach (var provider in candidates)
        {
            ct.ThrowIfCancellationRequested();
            IAsyncEnumerator<string>? enumerator = null;
            string? first = null;
            var hasFirst = false;
            try
            {
                enumerator = open(provider).GetAsyncEnumerator(ct);
                hasFirst = await enumerator.MoveNextAsync();
                if (hasFirst) first = enumerator.Current;
            }
            catch (Exception ex) when (!IsCallerCancellation(ex, ct))
            {
                last = ex;
                failures[provider.ProviderName] = ex.Message;
                _logger.LogWarning(ex, "{Operation} failed on {Provider} before the first token; trying the next provider", operation, provider.ProviderName);
                if (enumerator != null) await enumerator.DisposeAsync();
                continue;
            }

            try
            {
                _logger.LogDebug("{Operation} served by {Provider}", operation, provider.ProviderName);
                if (hasFirst)
                {
                    yield return first!;
                    while (await enumerator.MoveNextAsync())
                        yield return enumerator.Current;
                }
            }
            finally
            {
                await enumerator.DisposeAsync();
            }
            yield break;
        }

        throw Unavailable(operation, failures, last);
    }

    public async Task<AgentLoopResult> RunWithToolsAsync(
        string systemPrompt,
        string userInput,
        List<AgentToolDefinition> tools,
        Func<AgentToolCall, Task<string>> toolExecutor,
        Func<AgentRunStep, Task>? onStep = null,
        int maxIterations = 5,
        string? modelOverride = null,
        CancellationToken ct = default)
    {
        var failures = new Dictionary<string, string>();
        Exception? last = null;

        foreach (var provider in Candidates(modelOverride))
        {
            ct.ThrowIfCancellationRequested();
            // Once a step has been reported or a tool has run, the run has side
            // effects the caller can see: retrying elsewhere would repeat them.
            var started = false;
            async Task<string> Execute(AgentToolCall call) { started = true; return await toolExecutor(call); }
            Func<AgentRunStep, Task>? report = onStep == null ? null : step => { started = true; return onStep(step); };

            var sw = Stopwatch.StartNew();
            try
            {
                var model = ModelFor(provider, modelOverride);
                _logger.LogInformation("Running agent with tools via {Provider} (model: {Model})", provider.ProviderName, model ?? "default");
                var result = await provider.RunWithToolsAsync(systemPrompt, userInput, tools, Execute, report, maxIterations, model, ct);
                await Record("Tools", provider.ProviderName, model, result.TokensUsed, sw.ElapsedMilliseconds);
                return result;
            }
            catch (Exception ex) when (!started && !IsCallerCancellation(ex, ct))
            {
                last = ex;
                failures[provider.ProviderName] = ex.Message;
                _logger.LogWarning(ex, "Tool run failed on {Provider} before its first step; trying the next provider", provider.ProviderName);
            }
        }

        throw Unavailable("Tools", failures, last);
    }

    // ── Prompt-builder helpers (all fail over, none return canned text) ─────

    public Task<GoalSuggestionsResult> GenerateGoalSuggestionsAsync(string intent, string mode = "intent", CancellationToken ct = default) =>
        FailoverAsync("GoalSuggestions", Candidates(), p => p.GenerateGoalSuggestionsAsync(intent, mode, ct), ct);

    public Task<string> GeneratePromptFromGoalsAsync(string intent, List<string> selectedGoals, string? additionalContext, CancellationToken ct = default) =>
        FailoverAsync("PromptFromGoals", Candidates(), p => p.GeneratePromptFromGoalsAsync(intent, selectedGoals, additionalContext, ct), ct);

    public Task<List<string>> GenerateRefinementSuggestionsAsync(string currentPrompt, CancellationToken ct = default) =>
        FailoverAsync("RefinementSuggestions", Candidates(), p => p.GenerateRefinementSuggestionsAsync(currentPrompt, ct), ct);

    public Task<string> RefinePromptAsync(string currentPrompt, List<string> selectedRefinements, string? additionalContext, CancellationToken ct = default) =>
        FailoverAsync("RefinePrompt", Candidates(), p => p.RefinePromptAsync(currentPrompt, selectedRefinements, additionalContext, ct), ct);

    public Task<List<string>> GenerateGoalSuggestionsWithPersonaAsync(string intent, string style, string category, string? personaPrompt, CancellationToken ct = default) =>
        FailoverAsync("PersonaGoalSuggestions", Candidates(), p => p.GenerateGoalSuggestionsWithPersonaAsync(intent, style, category, personaPrompt, ct), ct);

    public Task<string> GeneratePromptWithPersonaAsync(string intent, List<string> selectedGoals, string? additionalContext, string? personaPrompt, CancellationToken ct = default) =>
        FailoverAsync("PersonaPrompt", Candidates(), p => p.GeneratePromptWithPersonaAsync(intent, selectedGoals, additionalContext, personaPrompt, ct), ct);

    public Task<string> TranscribeAudioAsync(Stream audioStream, string fileName, CancellationToken ct = default)
    {
        // A provider that tried and failed may have consumed the stream; rewind
        // it for the next one when possible. (Providers without transcription
        // throw NotSupportedException without reading it.)
        var start = audioStream.CanSeek ? audioStream.Position : 0;
        return FailoverAsync("Transcribe", Candidates(), p =>
        {
            if (audioStream.CanSeek) audioStream.Position = start;
            return p.TranscribeAudioAsync(audioStream, fileName, ct);
        }, ct);
    }

    public Task<string> RefineTranscriptionToIntentAsync(string transcription, CancellationToken ct = default) =>
        FailoverAsync("RefineTranscription", Candidates(), p => p.RefineTranscriptionToIntentAsync(transcription, ct), ct);

    public Task<string> QuickRefineAsync(string currentPrompt, string refinementInstruction, CancellationToken ct = default) =>
        FailoverAsync("QuickRefine", Candidates(), p => p.QuickRefineAsync(currentPrompt, refinementInstruction, ct), ct);

    public Task<string> GeneratePersonaAsync(string description, CancellationToken ct = default) =>
        FailoverAsync("GeneratePersona", Candidates(), p => p.GeneratePersonaAsync(description, ct), ct);

    public async Task<string> DescribeScreenAsync(string base64Image, CancellationToken ct = default)
    {
        // Optional enrichment for prompt generation: an empty description is a
        // valid "nothing to add", so failure here is not an outage.
        foreach (var provider in Candidates(filter: p => p.SupportsVision))
        {
            try
            {
                var result = await provider.DescribeScreenAsync(base64Image, ct);
                if (!string.IsNullOrWhiteSpace(result)) return result;
            }
            catch (Exception ex) when (!IsCallerCancellation(ex, ct))
            {
                _logger.LogWarning(ex, "DescribeScreenAsync failed on {Provider}", provider.ProviderName);
            }
        }
        return string.Empty;
    }

    public async Task<ContentModerationResult> ModerateContentAsync(string content, CancellationToken ct = default)
    {
        // Moderation fails open (not flagged) so a moderation outage doesn't
        // block every prompt; it is logged so the gap is visible.
        foreach (var provider in Candidates())
        {
            try
            {
                return await provider.ModerateContentAsync(content, ct);
            }
            catch (Exception ex) when (!IsCallerCancellation(ex, ct))
            {
                _logger.LogWarning(ex, "Moderation failed with {Provider}", provider.ProviderName);
            }
        }
        _logger.LogWarning("Content moderation unavailable on every provider; allowing the content");
        return new ContentModerationResult { IsFlagged = false, FlaggedCategories = new List<string>() };
    }

    // ── Provider management ─────────────────────────────────────────────────

    public List<ProviderStatus> GetProviderStatuses() =>
        _providers.Select(p => new ProviderStatus
        {
            Name = p.ProviderName,
            IsAvailable = p.IsAvailable,
            SupportedModels = p.SupportedModels,
        }).ToList();

    public async Task<ProviderStatus> TestProviderAsync(string providerName, CancellationToken ct = default)
    {
        var provider = _providers.FirstOrDefault(p => p.ProviderName == providerName);
        if (provider == null)
            return new ProviderStatus { Name = providerName, IsAvailable = false, Error = "Provider not found" };

        try
        {
            await provider.TestPromptAsync(new PromptTestRequest { PromptContent = "Say 'Hello'", UserInput = "" }, ct);
            return new ProviderStatus
            {
                Name = provider.ProviderName,
                IsAvailable = true,
                SupportedModels = provider.SupportedModels,
                LastTestResult = "Success",
            };
        }
        catch (Exception ex)
        {
            return new ProviderStatus { Name = provider.ProviderName, IsAvailable = false, Error = ex.Message };
        }
    }
}

public class ProviderStatus
{
    public string Name { get; set; } = "";
    public bool IsAvailable { get; set; }
    public List<string> SupportedModels { get; set; } = new();
    public string? Error { get; set; }
    public string? LastTestResult { get; set; }
}
