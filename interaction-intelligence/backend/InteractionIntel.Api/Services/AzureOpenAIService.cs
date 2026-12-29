using System.ClientModel.Primitives;
using Azure;
using Azure.AI.OpenAI;
using OpenAI.Chat;
using InteractionIntel.Api.Models;
using InteractionIntel.Api.Services.Security;
using System.Runtime.CompilerServices;

namespace InteractionIntel.Api.Services;

public class AzureOpenAIService : IAIService
{
    private readonly AzureOpenAIClient? _client;
    private readonly string _deploymentName;
    private readonly ILogger<AzureOpenAIService> _logger;

    public bool IsAvailable => _client != null;
    public string ProviderName => "AzureOpenAI";
    public List<string> SupportedModels => new() { _deploymentName };
    // Deployments are gpt-4o / gpt-5-class models, which all read images.
    public bool SupportsVision => IsAvailable;

    public AzureOpenAIService(IConfiguration configuration, ILogger<AzureOpenAIService> logger)
        : this(configuration["AzureOpenAI:Endpoint"], configuration["AzureOpenAI:ApiKey"],
               AiModelDefaults.AzureDeployment(configuration), logger, guardEndpoint: false)
    {
    }

    /// <param name="guardEndpoint">True for an endpoint a user typed in (their own Azure
    /// resource): requests then go through the SSRF-guarded client, which refuses
    /// private and metadata addresses. The operator's endpoint is trusted.</param>
    public AzureOpenAIService(string? endpoint, string? apiKey, string deploymentName, ILogger<AzureOpenAIService> logger, bool guardEndpoint)
    {
        _logger = logger;
        _deploymentName = deploymentName;

        if (string.IsNullOrEmpty(endpoint) || string.IsNullOrEmpty(apiKey) || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
        {
            _client = null;
            if (!guardEndpoint) _logger.LogInformation("Azure OpenAI not configured (endpoint or key missing).");
            return;
        }

        var options = new AzureOpenAIClientOptions();
        if (guardEndpoint)
        {
            if (!OutboundHttp.TryValidateUrl(endpoint, out _, out var error))
            {
                _client = null;
                _logger.LogWarning("Refusing user Azure OpenAI endpoint: {Error}", error);
                return;
            }
            options.Transport = new HttpClientPipelineTransport(OutboundHttp.Shared);
        }

        _client = new AzureOpenAIClient(uri, new AzureKeyCredential(apiKey), options);
        _logger.LogDebug("Azure OpenAI initialised with deployment: {Deployment}", _deploymentName);
    }

    private ChatClient Chat(string? deploymentOverride = null)
        => _client!.GetChatClient(deploymentOverride ?? _deploymentName);

    // ── Multimodal chat ─────────────────────────────────────────────────────

    public async Task<AiChatResult> CompleteChatAsync(IReadOnlyList<AiMessage> messages, AiChatOptions? options = null, CancellationToken ct = default)
    {
        if (!IsAvailable) throw new InvalidOperationException("Azure OpenAI is not configured.");
        var deployment = options?.Model ?? _deploymentName;
        var resp = await Chat(deployment).CompleteChatAsync(OpenAIChatMapping.ToOpenAI(messages),
            AzureChatOptions.For(deployment, maxOutputTokens: options?.MaxOutputTokens), ct);
        var text = resp.Value.Content.Count > 0 ? resp.Value.Content[0].Text : string.Empty;
        return new AiChatResult(text ?? string.Empty, ProviderName, deployment, resp.Value.Usage?.TotalTokenCount ?? 0);
    }

    public async IAsyncEnumerable<string> StreamChatAsync(IReadOnlyList<AiMessage> messages, AiChatOptions? options = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!IsAvailable) throw new InvalidOperationException("Azure OpenAI is not configured.");
        var deployment = options?.Model ?? _deploymentName;
        await foreach (var update in Chat(deployment).CompleteChatStreamingAsync(OpenAIChatMapping.ToOpenAI(messages),
                           AzureChatOptions.For(deployment, maxOutputTokens: options?.MaxOutputTokens), ct))
            foreach (var part in update.ContentUpdate)
                if (!string.IsNullOrEmpty(part.Text)) yield return part.Text;
    }
    // ── Core: chat completion ────────────────────────────────────────────────

    public async Task<PromptTestResponse> TestPromptAsync(PromptTestRequest request, CancellationToken ct = default)
    {
        if (!IsAvailable) throw new InvalidOperationException("Azure OpenAI is not configured.");

        var msgs = new List<ChatMessage>();
        if (!string.IsNullOrWhiteSpace(request.PromptContent))
            msgs.Add(new SystemChatMessage(request.PromptContent));

        // RAG context documents, injected the same way OpenAIService and
        // BedrockService do — Azure used to drop them silently.
        if (request.ContextDocuments?.Count > 0)
        {
            var contextText = "--- Retrieved Context ---\n" +
                string.Join("\n\n", request.ContextDocuments.Select((doc, i) =>
                    $"[{(string.IsNullOrWhiteSpace(doc.Source) ? $"Document {i + 1}" : doc.Source)}]:\n{doc.Content}"));
            msgs.Add(new UserChatMessage(contextText));
            msgs.Add(new AssistantChatMessage("Understood. I have reviewed the provided context and will use it to inform my response."));
        }

        msgs.Add(new UserChatMessage(request.UserInput ?? string.Empty));

        // request.Model is a model id; an Azure deployment has its own name, so it is not used here.
        var deployment = _deploymentName;
        var resp = await Chat(deployment).CompleteChatAsync(msgs, AzureChatOptions.For(deployment), ct);
        return new PromptTestResponse
        {
            Result = resp.Value.Content[0].Text,
            Model = deployment,
            TokensUsed = resp.Value.Usage.TotalTokenCount
        };
    }

    public async IAsyncEnumerable<string> StreamExecuteAsync(
        string systemPrompt,
        List<ConversationMessage> messages,
        string? modelOverride,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!IsAvailable) throw new InvalidOperationException("Azure OpenAI is not configured.");

        var chatMessages = new List<ChatMessage>();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            chatMessages.Add(new SystemChatMessage(systemPrompt));
        foreach (var m in messages)
            chatMessages.Add(m.Role == "user"
                ? (ChatMessage)new UserChatMessage(m.Content)
                : new AssistantChatMessage(m.Content));

        await foreach (var update in Chat(modelOverride).CompleteChatStreamingAsync(chatMessages, cancellationToken: ct))
            foreach (var part in update.ContentUpdate)
                yield return part.Text;
    }

    // ── Agent tool-calling loop ──────────────────────────────────────────────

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
        if (!IsAvailable) throw new InvalidOperationException("Azure OpenAI is not configured.");

        var chatClient = Chat(modelOverride);
        var options = AzureChatOptions.For(modelOverride ?? _deploymentName, temperature: 0.7f);

        foreach (var t in tools)
            options.Tools.Add(ChatTool.CreateFunctionTool(
                functionName: t.Name,
                functionDescription: t.Description,
                functionParameters: BinaryData.FromString(t.ParametersSchema)));

        if (tools.Count > 0)
            options.ToolChoice = ChatToolChoice.CreateAutoChoice();

        var chatMessages = new List<ChatMessage>();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            chatMessages.Add(new SystemChatMessage(systemPrompt));
        chatMessages.Add(new UserChatMessage(userInput));

        var steps = new List<AgentRunStep>();
        var totalTokens = 0;

        for (var iteration = 1; iteration <= maxIterations; iteration++)
        {
            var response = await chatClient.CompleteChatAsync(chatMessages, options, ct);
            totalTokens += response.Value.Usage.TotalTokenCount;

            if (response.Value.FinishReason == ChatFinishReason.ToolCalls)
            {
                chatMessages.Add(new AssistantChatMessage(response.Value));

                foreach (var toolCall in response.Value.ToolCalls)
                {
                    var argsJson = toolCall.FunctionArguments.ToString();
                    var call = new AgentToolCall(toolCall.Id, toolCall.FunctionName, argsJson);

                    var callStep = new AgentRunStep("tool_call", argsJson, ToolName: toolCall.FunctionName, ToolInput: argsJson);
                    steps.Add(callStep);
                    if (onStep != null) await onStep(callStep);

                    string toolOutput;
                    try { toolOutput = await toolExecutor(call); }
                    catch (Exception ex) { toolOutput = $"Tool error: {ex.Message}"; }

                    var resultStep = new AgentRunStep("tool_result", toolOutput, ToolName: toolCall.FunctionName, ToolOutput: toolOutput);
                    steps.Add(resultStep);
                    if (onStep != null) await onStep(resultStep);

                    chatMessages.Add(new ToolChatMessage(toolCall.Id, toolOutput));
                }
                continue;
            }

            var output = response.Value.Content.Count > 0 ? response.Value.Content[0].Text : string.Empty;
            var outStep = new AgentRunStep("output", output);
            steps.Add(outStep);
            if (onStep != null) await onStep(outStep);
            return new AgentLoopResult(output, steps, totalTokens, iteration);
        }

        var maxStep = new AgentRunStep("output", "Maximum iterations reached.");
        steps.Add(maxStep);
        if (onStep != null) await onStep(maxStep);
        return new AgentLoopResult(maxStep.Content, steps, totalTokens, maxIterations);
    }

    // ── Prompt engineering helpers ──────────────────────────────────────────

    public async Task<GoalSuggestionsResult> GenerateGoalSuggestionsAsync(string intent, string mode = "intent", CancellationToken ct = default)
    {
        var isIntentMode = mode == "intent";
        var systemText = isIntentMode
            ? "You are an expert AI assistant helping users clarify what they want an AI prompt to do. " +
              "Based on the user's description, generate 20 clear intent statements — each describing a specific PURPOSE or USE CASE for the prompt. " +
              "Each intent should start with an action verb and describe what the AI should do. " +
              "Also suggest the best prompt style.\n\nReturn ONLY a JSON object:\n- \"goals\": array of 20 intent strings\n- \"suggestedStyle\": one of: professional, creative, technical, conversational, persuasive\n\nNo markdown, no explanations, just the raw JSON object."
            : "You are an expert AI assistant helping users define what they want to achieve. " +
              "Based on the user's intent, generate 20 clear, specific goal statements AND suggest the best prompt style.\n\nReturn ONLY a JSON object:\n- \"goals\": array of 20 goal strings\n- \"suggestedStyle\": one of: professional, creative, technical, conversational, persuasive\n\nNo markdown, no explanations, just the raw JSON object.";

        var msgs = new List<ChatMessage> { new SystemChatMessage(systemText), new UserChatMessage(intent) };
        var resp = await Chat().CompleteChatAsync(msgs, cancellationToken: ct);
        var raw = resp.Value.Content[0].Text;
        var parsed = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(LlmJson.ExtractJsonBlock(raw));
        var goals = System.Text.Json.JsonSerializer.Deserialize<List<string>>(parsed.GetProperty("goals").GetRawText()) ?? [];
        var style = parsed.TryGetProperty("suggestedStyle", out var se) ? se.GetString() ?? "professional" : "professional";
        return new GoalSuggestionsResult(goals, style);
    }

    public async Task<string> GeneratePromptFromGoalsAsync(string intent, List<string> selectedGoals, string? additionalContext, CancellationToken ct = default)
    {
        var goalsText = string.Join("\n", selectedGoals.Select((g, i) => $"{i + 1}. {g}"));
        var ctx = string.IsNullOrEmpty(additionalContext) ? "" : $"\n\nAdditional Context: {additionalContext}";
        var msgs = new List<ChatMessage>
        {
            new SystemChatMessage("You are an expert prompt engineer. Create a single, comprehensive, production-ready prompt that accomplishes all the selected objectives. Return ONLY the prompt text itself, no markdown, no explanations."),
            new UserChatMessage($"Intent: {intent}\n\nGoals:\n{goalsText}{ctx}\n\nGenerate a detailed prompt addressing the intent and all objectives.")
        };
        var resp = await Chat().CompleteChatAsync(msgs, cancellationToken: ct);
        return resp.Value.Content[0].Text;
    }

    public async Task<List<string>> GenerateRefinementSuggestionsAsync(string currentPrompt, CancellationToken ct = default)
    {
        var msgs = new List<ChatMessage>
        {
            new SystemChatMessage("You are an expert prompt engineer. Generate 20 specific refinement suggestions for the given prompt. Return ONLY a JSON array of 20 strings, no markdown, no explanations."),
            new UserChatMessage($"Current Prompt:\n{currentPrompt}\n\nGenerate 20 refinement suggestions.")
        };
        var resp = await Chat().CompleteChatAsync(msgs, cancellationToken: ct);
        return System.Text.Json.JsonSerializer.Deserialize<List<string>>(LlmJson.ExtractJsonBlock(resp.Value.Content[0].Text)) ?? [];
    }

    public async Task<string> RefinePromptAsync(string currentPrompt, List<string> selectedRefinements, string? additionalContext, CancellationToken ct = default)
    {
        var refinementsText = string.Join("\n", selectedRefinements.Select((r, i) => $"{i + 1}. {r}"));
        var ctx = string.IsNullOrEmpty(additionalContext) ? "" : $"\n\nAdditional Instructions: {additionalContext}";
        var msgs = new List<ChatMessage>
        {
            new SystemChatMessage("You are an expert prompt engineer. Apply the selected refinements to improve the prompt. Return ONLY the refined prompt text, no markdown, no explanations."),
            new UserChatMessage($"Current Prompt:\n{currentPrompt}\n\nRefinements:\n{refinementsText}{ctx}")
        };
        var resp = await Chat().CompleteChatAsync(msgs, cancellationToken: ct);
        return resp.Value.Content[0].Text;
    }

    public async Task<List<string>> GenerateGoalSuggestionsWithPersonaAsync(string intent, string style, string category, string? personaPrompt, CancellationToken ct = default)
    {
        var personaCtx = string.IsNullOrEmpty(personaPrompt) ? "" : $"\n\nPersona: {personaPrompt}";
        var msgs = new List<ChatMessage>
        {
            new SystemChatMessage("You are an expert AI assistant. Generate 20 specific goal suggestions for the given intent and persona. Return ONLY a JSON array of 20 strings, no markdown."),
            new UserChatMessage($"Intent: {intent}\nStyle: {style}\nCategory: {category}{personaCtx}")
        };
        var resp = await Chat().CompleteChatAsync(msgs, cancellationToken: ct);
        return System.Text.Json.JsonSerializer.Deserialize<List<string>>(LlmJson.ExtractJsonBlock(resp.Value.Content[0].Text)) ?? [];
    }

    public async Task<string> GeneratePromptWithPersonaAsync(string intent, List<string> selectedGoals, string? additionalContext, string? personaPrompt, CancellationToken ct = default)
    {
        var goalsText = string.Join("\n", selectedGoals.Select((g, i) => $"{i + 1}. {g}"));
        var ctx = string.IsNullOrEmpty(additionalContext) ? "" : $"\n\nAdditional Context: {additionalContext}";
        var personaCtx = string.IsNullOrEmpty(personaPrompt) ? "" : $"\n\nPersona: {personaPrompt}";
        var msgs = new List<ChatMessage>
        {
            new SystemChatMessage("You are an expert prompt engineer. Create a production-ready prompt for the intent and goals, taking the persona into account. Return ONLY the prompt text."),
            new UserChatMessage($"Intent: {intent}\n\nGoals:\n{goalsText}{ctx}{personaCtx}")
        };
        var resp = await Chat().CompleteChatAsync(msgs, cancellationToken: ct);
        return resp.Value.Content[0].Text;
    }

    public async Task<string> QuickRefineAsync(string currentPrompt, string refinementInstruction, CancellationToken ct = default)
    {
        var msgs = new List<ChatMessage>
        {
            new SystemChatMessage("You are an expert prompt engineer. Apply the refinement instruction to improve the prompt. Return ONLY the refined prompt text."),
            new UserChatMessage($"Prompt:\n{currentPrompt}\n\nRefinement: {refinementInstruction}")
        };
        var resp = await Chat().CompleteChatAsync(msgs, cancellationToken: ct);
        return resp.Value.Content[0].Text;
    }

    public async Task<string> GeneratePersonaAsync(string description, CancellationToken ct = default)
    {
        var msgs = new List<ChatMessage>
        {
            new SystemChatMessage("You are an expert at creating AI personas. Generate a detailed system prompt for the described persona. Return ONLY the system prompt text."),
            new UserChatMessage(description)
        };
        var resp = await Chat().CompleteChatAsync(msgs, cancellationToken: ct);
        return resp.Value.Content[0].Text;
    }

    public Task<string> DescribeScreenAsync(string base64Image, CancellationToken ct = default)
        => Task.FromResult(string.Empty);

    public Task<string> TranscribeAudioAsync(Stream audioStream, string fileName, CancellationToken ct = default)
        => throw new NotSupportedException("Audio transcription is not supported via Azure OpenAI in this implementation.");

    public Task<string> RefineTranscriptionToIntentAsync(string transcription, CancellationToken ct = default)
        => Task.FromResult(transcription);

    public Task<ContentModerationResult> ModerateContentAsync(string content, CancellationToken ct = default)
        => Task.FromResult(new ContentModerationResult { IsFlagged = false });

}
