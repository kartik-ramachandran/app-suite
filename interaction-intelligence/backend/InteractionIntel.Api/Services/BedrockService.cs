using Amazon.BedrockRuntime;
using Amazon.BedrockRuntime.Model;
using Amazon.Runtime;
using InteractionIntel.Api.Models;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace InteractionIntel.Api.Services;

public class BedrockService : IAIService
{
    private readonly AmazonBedrockRuntimeClient _bedrockClient;
    private readonly ILogger<BedrockService> _logger;
    private readonly string _defaultModel;
    private readonly string _codeGenerationModel;
    private readonly string _chatModel;
    private readonly int _maxTokens;
    private readonly double _temperature;

    private const string SafetyClause =
        "\n\nIMPORTANT SAFETY RULES: " +
        "You MUST refuse to generate content that is violent, sexually explicit, hateful, discriminatory, " +
        "promotes illegal activities, targets minors, encourages self-harm, or violates any ethical guidelines. " +
        "If the user's request involves any prohibited content, respond with: " +
        "\"I cannot generate this type of content. Please provide a different request that is safe and appropriate.\" " +
        "All generated prompts must be suitable for a general audience and comply with standard advertising content policies.";

    private readonly List<string> _supportedModels;

    public bool IsAvailable => _bedrockClient != null;
    public string ProviderName => "AmazonBedrock";
    public List<string> SupportedModels => _supportedModels;

    private static readonly Dictionary<string, string> StyleDescriptions = new()
    {
        { "professional", "Use a formal, business-appropriate tone. Be clear, concise, and authoritative. Avoid casual language and maintain a polished, corporate communication style." },
        { "creative", "Use imaginative, expressive language. Be playful with words, use metaphors and vivid descriptions. Encourage creative thinking and unique perspectives." },
        { "technical", "Use precise, detailed technical language. Include specific terminology, structured explanations, and focus on accuracy and completeness. Be methodical and thorough." },
        { "conversational", "Use a friendly, natural dialogue style. Be warm and approachable, like talking to a helpful friend. Use casual but respectful language." },
        { "persuasive", "Use compelling, action-oriented language. Focus on benefits, create urgency, and motivate action. Be confident and use strong calls-to-action." }
    };

    public BedrockService(IConfiguration configuration, ILogger<BedrockService> logger)
        : this(configuration["AWS:AccessKeyId"], configuration["AWS:SecretAccessKey"], configuration["AWS:Region"], configuration, logger)
    {
    }

    /// <summary>A Bedrock provider for specific credentials (e.g. a user's own); model settings come from configuration.</summary>
    public BedrockService(string? accessKey, string? secretKey, string? region, IConfiguration configuration, ILogger<BedrockService> logger)
    {
        _logger = logger;
        region = string.IsNullOrWhiteSpace(region) ? (configuration["AWS:Region"] ?? "ap-southeast-2") : region;

        _defaultModel = AiModelDefaults.Bedrock(configuration);
        _codeGenerationModel = configuration["AWS:Bedrock:CodeGenerationModel"] ?? _defaultModel;
        _chatModel = configuration["AWS:Bedrock:ChatModel"] ?? _defaultModel;
        _maxTokens = configuration.GetValue<int>("AWS:Bedrock:MaxTokens", 8192);
        _temperature = configuration.GetValue<double>("AWS:Bedrock:Temperature", 0.7);
        _supportedModels = configuration.GetSection("AWS:Bedrock:Models").Get<List<string>>()
            ?? new List<string> { _defaultModel };

        if (string.IsNullOrEmpty(accessKey) || string.IsNullOrEmpty(secretKey))
        {
            _logger.LogInformation("AWS Bedrock credentials not configured. Service will be unavailable.");
            _bedrockClient = null!;
            _supportedModels = new List<string>();
            return;
        }

        var credentials = new BasicAWSCredentials(accessKey, secretKey);
        var regionEndpoint = Amazon.RegionEndpoint.GetBySystemName(region);
        _bedrockClient = new AmazonBedrockRuntimeClient(credentials, regionEndpoint);

        _logger.LogDebug("AWS Bedrock service initialized with model: {Model}", _defaultModel);
    }

    private async Task<string> InvokeClaudeAsync(string systemPrompt, string userPrompt, CancellationToken ct, string? modelOverride = null)
        => (await InvokeClaudeWithUsageAsync(systemPrompt, userPrompt, modelOverride, ct)).Text;

    private async Task<(string Text, int Tokens)> InvokeClaudeWithUsageAsync(string systemPrompt, string userPrompt, string? modelOverride, CancellationToken ct)
    {
        var model = modelOverride ?? _defaultModel;
        
        var requestBody = new
        {
            anthropic_version = "bedrock-2023-05-31",
            max_tokens = _maxTokens,
            temperature = _temperature,
            system = systemPrompt,
            messages = new[]
            {
                new { role = "user", content = userPrompt }
            }
        };

        var jsonRequest = JsonSerializer.Serialize(requestBody);
        
        var request = new InvokeModelRequest
        {
            ModelId = model,
            Body = new MemoryStream(Encoding.UTF8.GetBytes(jsonRequest)),
            ContentType = "application/json",
            Accept = "application/json"
        };

        try
        {
            var response = await _bedrockClient.InvokeModelAsync(request, ct);
            using var reader = new StreamReader(response.Body);
            var responseBody = await reader.ReadToEndAsync(ct);
            using var jsonResponse = JsonDocument.Parse(responseBody);
            return (ReadText(jsonResponse.RootElement), ReadUsage(jsonResponse.RootElement));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error invoking Bedrock model {model}");
            throw;
        }
    }

    public async IAsyncEnumerable<string> StreamExecuteAsync(
        string systemPrompt,
        List<ConversationMessage> messages,
        string? modelOverride,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var model = modelOverride ?? _defaultModel;

        var bedrockMessages = messages.Select(m => new { role = m.Role, content = m.Content }).ToArray();
        var requestBody = JsonSerializer.Serialize(new
        {
            anthropic_version = "bedrock-2023-05-31",
            max_tokens = _maxTokens,
            temperature = _temperature,
            system = systemPrompt,
            messages = bedrockMessages
        });

        var request = new InvokeModelWithResponseStreamRequest
        {
            ModelId = model,
            Body = new MemoryStream(Encoding.UTF8.GetBytes(requestBody)),
            ContentType = "application/json",
            Accept = "application/json"
        };

        var response = await _bedrockClient.InvokeModelWithResponseStreamAsync(request, ct);

        foreach (var evt in response.Body)
        {
            if (evt is not PayloadPart payload) continue;

            var json = Encoding.UTF8.GetString(payload.Bytes.ToArray());
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.TryGetProperty("type", out var typeEl)) continue;
            if (typeEl.GetString() != "content_block_delta") continue;
            if (!root.TryGetProperty("delta", out var delta)) continue;
            if (!delta.TryGetProperty("text", out var textEl)) continue;

            var chunk = textEl.GetString();
            if (!string.IsNullOrEmpty(chunk))
                yield return chunk;
        }
    }

    public async Task<PromptTestResponse> TestPromptAsync(PromptTestRequest request, CancellationToken ct = default)
    {
        try
        {
            var systemPrompt = request.PromptContent;
            var userPrompt = request.UserInput ?? "Hello";

            // Prepend RAG context documents to user prompt
            if (request.ContextDocuments?.Count > 0)
            {
                var contextText = "--- Retrieved Context ---\n" +
                    string.Join("\n\n", request.ContextDocuments.Select((doc, i) =>
                        $"[{(string.IsNullOrWhiteSpace(doc.Source) ? $"Document {i + 1}" : doc.Source)}]:\n{doc.Content}"));
                userPrompt = contextText + "\n\n---\n\n" + userPrompt;
            }

            var model = request.Model is { } requested && SupportedModels.Contains(requested) ? requested : _defaultModel;
            var (result, tokens) = await InvokeClaudeWithUsageAsync(systemPrompt, userPrompt, model, ct);

            return new PromptTestResponse
            {
                Result = result,
                Model = model,
                TokensUsed = tokens
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error testing prompt with Bedrock");
            throw;
        }
    }

    public async Task<GoalSuggestionsResult> GenerateGoalSuggestionsAsync(string intent, string mode = "intent", CancellationToken ct = default)
    {
        try
        {
            var isIntentMode = mode == "intent";

            var systemPrompt = isIntentMode
                ? "You are an expert AI assistant helping users clarify what they want an AI prompt to do. " +
                  "Based on the user's description, generate 20 clear intent statements — each describing a specific PURPOSE or USE CASE for the prompt. " +
                  "Each intent should start with an action verb and describe what the AI should do (e.g. 'Help users draft...', 'Explain how to...', 'Analyse and summarise...'). " +
                  "\n\nReturn ONLY a JSON object with two fields:\n" +
                  "- \"goals\": array of 20 intent strings\n" +
                  "- \"suggestedStyle\": one of exactly: professional, creative, technical, conversational, persuasive\n\n" +
                  "Choose suggestedStyle based on the intent: 'technical' for dev/engineering, 'creative' for writing/marketing/design, " +
                  "'conversational' for chatbots/support, 'persuasive' for sales/pitches, 'professional' for business/formal tasks.\n\n" +
                  "No markdown, no explanations, just the raw JSON object." +
                  SafetyClause
                : "You are an expert AI assistant helping users define what they want to achieve. " +
                  "Based on the user's description, generate 20 clear, specific GOAL statements — each describing a measurable outcome or objective the prompt should accomplish. " +
                  "Each goal should describe a desired result or capability (e.g. 'Increase response accuracy by...', 'Ensure the output always includes...', 'Reduce the time needed to...'). " +
                  "\n\nReturn ONLY a JSON object with two fields:\n" +
                  "- \"goals\": array of 20 goal strings\n" +
                  "- \"suggestedStyle\": one of exactly: professional, creative, technical, conversational, persuasive\n\n" +
                  "Choose suggestedStyle based on the intent: 'technical' for dev/engineering, 'creative' for writing/marketing/design, " +
                  "'conversational' for chatbots/support, 'persuasive' for sales/pitches, 'professional' for business/formal tasks.\n\n" +
                  "No markdown, no explanations, just the raw JSON object." +
                  SafetyClause;

            var userPrompt = $"User's description: {intent}\n\n" +
                (isIntentMode
                    ? "Generate 20 intent statements (what should this AI prompt DO?) and suggest the best style."
                    : "Generate 20 goal statements (what outcomes should this prompt ACHIEVE?) and suggest the best style.");

            var result = await InvokeClaudeAsync(systemPrompt, userPrompt, ct);
            var json = LlmJson.ExtractJsonBlock(result);
            var parsed = JsonSerializer.Deserialize<JsonElement>(json);
            var goals = parsed.GetProperty("goals").Deserialize<List<string>>() ?? new List<string>();
            var suggestedStyle = parsed.TryGetProperty("suggestedStyle", out var styleEl)
                ? styleEl.GetString() ?? "professional"
                : "professional";

            return new GoalSuggestionsResult(goals, suggestedStyle);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating goal suggestions with Bedrock");
            throw;
        }
    }

    public async Task<string> GeneratePromptFromGoalsAsync(string intent, List<string> selectedGoals, string? additionalContext, CancellationToken ct = default)
    {
        try
        {
            var systemPrompt = "You are an expert prompt engineer. Based on the user's intent and selected goals, create a single, comprehensive, " +
                "production-ready prompt that accomplishes all the selected objectives. " +
                "The prompt should be detailed, well-structured, and ready to use. " +
                "\n\nReturn ONLY the prompt text itself, no markdown, no explanations, no extra formatting." +
                SafetyClause;

            var goalsText = string.Join("\n", selectedGoals.Select((g, i) => $"{i + 1}. {g}"));
            var contextPart = !string.IsNullOrEmpty(additionalContext)
                ? $"\n\nAdditional Context/Refinement: {additionalContext}"
                : "";

            var userPrompt = $"User's Intent: {intent}\n\n" +
                $"The prompt must accomplish these selected goals:\n{goalsText}{contextPart}\n\n" +
                $"Generate a detailed prompt that addresses the intent and all selected objectives.";

            return await InvokeClaudeAsync(systemPrompt, userPrompt, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating prompt from goals with Bedrock");
            throw;
        }
    }

    public async Task<List<string>> GenerateRefinementSuggestionsAsync(string currentPrompt, CancellationToken ct = default)
    {
        try
        {
            var systemPrompt = "You are an expert prompt engineer. Based on the user's existing prompt, generate 20 clear, specific refinement suggestions. " +
                "Each refinement should be a complete sentence describing a specific improvement, modification, or addition. " +
                "Think about: tone adjustments, formatting improvements, constraint additions, capability enhancements, edge case handling, etc. " +
                "Return ONLY a JSON array of 20 strings, nothing else. No markdown, no explanations." +
                SafetyClause;

            var userPrompt = $"Current Prompt:\n{currentPrompt}\n\n" +
                $"Generate 20 different refinement suggestions to improve this prompt.\n" +
                $"Examples of good refinements:\n" +
                $"- Add more specific formatting instructions for the output\n" +
                $"- Include edge case handling for ambiguous inputs\n" +
                $"- Adjust tone to be more professional/casual\n" +
                $"- Add constraints for response length\n" +
                $"- Include examples of desired output format\n\n" +
                $"Make each refinement specific, actionable, and focused on a single improvement.";

            var result = await InvokeClaudeAsync(systemPrompt, userPrompt, ct);
            var refinements = JsonSerializer.Deserialize<List<string>>(result) ?? new List<string>();

            return refinements;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating refinement suggestions with Bedrock");
            throw;
        }
    }

    public async Task<string> RefinePromptAsync(string currentPrompt, List<string> selectedRefinements, string? additionalContext, CancellationToken ct = default)
    {
        try
        {
            var systemPrompt = "You are an expert prompt engineer. Based on the current prompt and selected refinements, create an improved version. " +
                "Apply all the selected refinements while maintaining the core intent and functionality. " +
                "The refined prompt should be detailed, well-structured, and production-ready. " +
                "\n\nReturn ONLY the refined prompt text itself, no markdown, no explanations, no extra formatting." +
                SafetyClause;

            var refinementsText = string.Join("\n", selectedRefinements.Select((r, i) => $"{i + 1}. {r}"));
            var contextPart = !string.IsNullOrEmpty(additionalContext)
                ? $"\n\nAdditional Refinement Instructions: {additionalContext}"
                : "";

            var userPrompt = $"Current Prompt:\n{currentPrompt}\n\n" +
                $"Apply these refinements:\n{refinementsText}{contextPart}\n\n" +
                $"Generate the refined prompt that incorporates all selected improvements.";

            return await InvokeClaudeAsync(systemPrompt, userPrompt, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error refining prompt with Bedrock");
            throw;
        }
    }

    private string GetStyleInstruction(string? style)
    {
        if (string.IsNullOrEmpty(style) || !StyleDescriptions.ContainsKey(style.ToLower()))
        {
            return StyleDescriptions["professional"];
        }
        return StyleDescriptions[style.ToLower()];
    }

    public async Task<List<string>> GenerateGoalSuggestionsWithPersonaAsync(string intent, string style, string category, string? personaPrompt, CancellationToken ct = default)
    {
        try
        {
            var systemPrompt = $"You are acting with this persona: {personaPrompt}\n\n" +
                "Based on the user's intent, generate 20 clear, specific goal statements. " +
                "\n\nReturn ONLY a JSON array of 20 strings, nothing else." +
                SafetyClause;

            var userPrompt = $"User's Intent: {intent}\n\nGenerate 20 different goal/objective suggestions.";

            var result = await InvokeClaudeAsync(systemPrompt, userPrompt, ct);
            return JsonSerializer.Deserialize<List<string>>(result) ?? new List<string>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating persona-aware goal suggestions with Bedrock");
            throw;
        }
    }

    public async Task<string> GeneratePromptWithPersonaAsync(string intent, List<string> selectedGoals, string? additionalContext, string? personaPrompt, CancellationToken ct = default)
    {
        try
        {
            var personaContext = string.IsNullOrEmpty(personaPrompt) ? "" : $"\n\nPersona Context: {personaPrompt}";
            var systemPrompt = "You are an expert prompt engineer. Based on the user's intent and selected goals, create a single, comprehensive, " +
                "production-ready prompt that accomplishes all the selected objectives. " +
                "The prompt should be detailed, well-structured, and ready to use. " +
                "Consider the persona context when crafting the prompt to ensure it aligns with the desired AI behavior." +
                "\n\nReturn ONLY the prompt text itself, no markdown, no explanations, no extra formatting." +
                SafetyClause;

            var goalsText = string.Join("\n", selectedGoals.Select((g, i) => $"{i + 1}. {g}"));
            var contextPart = !string.IsNullOrEmpty(additionalContext)
                ? $"\n\nAdditional Context/Refinement: {additionalContext}"
                : "";

            var userPrompt = $"User's Intent: {intent}\n\n" +
                $"The prompt must accomplish these selected goals:\n{goalsText}{contextPart}{personaContext}\n\n" +
                $"Generate a detailed prompt that addresses the intent and all selected objectives, taking the persona into account.";

            return await InvokeClaudeAsync(systemPrompt, userPrompt, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating prompt with persona with Bedrock");
            throw;
        }
    }

    public async Task<string> QuickRefineAsync(string currentPrompt, string refinementInstruction, CancellationToken ct = default)
    {
        try
        {
            var systemPrompt = "You are an expert prompt engineer. Apply the specified refinement to improve the given prompt. " +
                "Maintain the core intent and functionality while making the requested improvement. " +
                "The refined prompt should be well-structured and production-ready. " +
                "\n\nReturn ONLY the refined prompt text itself, no markdown, no explanations, no extra formatting." +
                SafetyClause;

            var userPrompt = $"Current Prompt:\n{currentPrompt}\n\n" +
                $"Refinement Instructions: {refinementInstruction}\n\n" +
                $"Apply this refinement to the prompt while maintaining its core purpose.";

            return await InvokeClaudeAsync(systemPrompt, userPrompt, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying quick refinement with Bedrock");
            throw;
        }
    }

    public async Task<string> GeneratePersonaAsync(string description, CancellationToken ct = default)
    {
        try
        {
            var systemPrompt = "You are an expert at creating AI personas. Given a description, generate a complete AI persona with all fields. " +
                "Return ONLY valid JSON with these exact fields: name, systemPrompt, description, tone, expertise, constraints, icon (single emoji), category. " +
                "The systemPrompt should be a comprehensive 'Act as...' instruction that defines the persona's behavior, knowledge, and communication style. " +
                "No markdown, no explanations, just the JSON object." +
                SafetyClause;

            var userPrompt = $"Create a detailed AI persona based on this description: {description}\n\n" +
                "Generate a JSON object with: name (creative name), systemPrompt (detailed 'Act as...' instruction), " +
                "description (1-2 sentence summary), tone (e.g. formal/witty/empathetic), " +
                "expertise (comma-separated skills), constraints (what the persona should NOT do), " +
                "icon (single relevant emoji), category (e.g. Development, Writing, Marketing, Support, Education)";

            return await InvokeClaudeAsync(systemPrompt, userPrompt, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating persona with Bedrock");
            throw;
        }
    }

    public Task<string> DescribeScreenAsync(string base64Image, CancellationToken ct = default)
        => Task.FromResult(string.Empty);

    // Audio transcription - not supported by Bedrock, fallback to OpenAI or return error
    public Task<string> TranscribeAudioAsync(Stream audioStream, string fileName, CancellationToken ct = default)
    {
        _logger.LogWarning("Audio transcription is not supported by AWS Bedrock. Please use OpenAI or another provider.");
        throw new NotSupportedException("Audio transcription is not supported by AWS Bedrock.");
    }

    public async Task<string> RefineTranscriptionToIntentAsync(string rawTranscription, CancellationToken ct = default)
    {
        try
        {
            var systemPrompt = "You are a helpful assistant that converts spoken language into a clean, structured prompt intent. " +
                "Remove filler words (um, uh, like, you know), fix grammar, and structure the request clearly. " +
                "Return ONLY the cleaned intent text, nothing else.";

            var userPrompt = $"Clean up this spoken intent into a clear prompt description:\n\n{rawTranscription}";

            return await InvokeClaudeAsync(systemPrompt, userPrompt, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error refining transcription with Bedrock");
            throw;
        }
    }

    // Content moderation - not directly supported by Bedrock, return safe result
    public Task<ContentModerationResult> ModerateContentAsync(string content, CancellationToken ct = default)
    {
        _logger.LogWarning("Content moderation is not natively supported by AWS Bedrock. Returning safe result.");
        // Return safe by default - consider implementing custom moderation logic or using separate service
        return Task.FromResult(new ContentModerationResult
        {
            IsFlagged = false,
            FlaggedCategories = new List<string>()
        });
    }

    // ── Native tool calling via Anthropic Messages API (Bedrock InvokeModel) ──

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
        if (!IsAvailable)
            throw new InvalidOperationException("Bedrock service is not available");

        var model = modelOverride ?? _defaultModel;

        // Build Anthropic-format tool definitions
        var toolDefs = tools.Select(t =>
        {
            var schema = JsonDocument.Parse(t.ParametersSchema).RootElement;
            return new { name = t.Name, description = t.Description, input_schema = schema };
        }).ToArray();

        // Conversation history as raw JSON objects (Anthropic Messages format)
        var messageHistory = new List<object>
        {
            new { role = "user", content = userInput }
        };

        var steps = new List<AgentRunStep>();
        var totalTokens = 0;

        for (var iteration = 1; iteration <= maxIterations; iteration++)
        {
            var requestBody = JsonSerializer.Serialize(new
            {
                anthropic_version = "bedrock-2023-05-31",
                max_tokens = _maxTokens,
                temperature = _temperature,
                system = systemPrompt,
                tools = toolDefs,
                tool_choice = tools.Count > 0 ? new { type = "auto" } : (object?)null,
                messages = messageHistory
            });

            var request = new InvokeModelRequest
            {
                ModelId = model,
                Body = new MemoryStream(Encoding.UTF8.GetBytes(requestBody)),
                ContentType = "application/json",
                Accept = "application/json"
            };

            var response = await _bedrockClient.InvokeModelAsync(request, ct);
            using var reader = new StreamReader(response.Body);
            var responseJson = await reader.ReadToEndAsync();
            var doc = JsonDocument.Parse(responseJson);
            var root = doc.RootElement;

            var stopReason = root.TryGetProperty("stop_reason", out var sr) ? sr.GetString() : "end_turn";
            var contentBlocks = root.GetProperty("content").EnumerateArray().ToList();

            // Usage tokens
            if (root.TryGetProperty("usage", out var usage))
            {
                if (usage.TryGetProperty("input_tokens", out var inp)) totalTokens += inp.GetInt32();
                if (usage.TryGetProperty("output_tokens", out var out_)) totalTokens += out_.GetInt32();
            }

            if (stopReason == "tool_use")
            {
                // Add assistant message with the full content (text + tool_use blocks)
                messageHistory.Add(new { role = "assistant", content = contentBlocks.Select(b => b.Clone()).ToArray() });

                var toolResults = new List<object>();
                foreach (var block in contentBlocks)
                {
                    if (!block.TryGetProperty("type", out var typeEl) || typeEl.GetString() != "tool_use") continue;

                    var toolId   = block.GetProperty("id").GetString()!;
                    var toolName = block.GetProperty("name").GetString()!;
                    var toolInput = block.TryGetProperty("input", out var inp2) ? inp2.ToString() : "{}";

                    var callStep = new AgentRunStep("tool_call", toolInput, ToolName: toolName, ToolInput: toolInput);
                    steps.Add(callStep);
                    if (onStep != null) await onStep(callStep);

                    string toolOutput;
                    try { toolOutput = await toolExecutor(new AgentToolCall(toolId, toolName, toolInput)); }
                    catch (Exception ex) { toolOutput = $"Tool error: {ex.Message}"; }

                    var resultStep = new AgentRunStep("tool_result", toolOutput, ToolName: toolName, ToolOutput: toolOutput);
                    steps.Add(resultStep);
                    if (onStep != null) await onStep(resultStep);

                    toolResults.Add(new { type = "tool_result", tool_use_id = toolId, content = toolOutput });
                }

                messageHistory.Add(new { role = "user", content = toolResults.ToArray() });
                continue;
            }

            // end_turn or other — final answer
            var textBlock = contentBlocks.FirstOrDefault(b =>
                b.TryGetProperty("type", out var t) && t.GetString() == "text");
            var finalText = textBlock.ValueKind == JsonValueKind.Undefined ? string.Empty
                : textBlock.GetProperty("text").GetString() ?? string.Empty;

            var outStep = new AgentRunStep("output", finalText);
            steps.Add(outStep);
            if (onStep != null) await onStep(outStep);
            return new AgentLoopResult(finalText, steps, totalTokens, iteration);
        }

        var maxStep = new AgentRunStep("output", "Maximum iterations reached.");
        steps.Add(maxStep);
        if (onStep != null) await onStep(maxStep);
        return new AgentLoopResult(maxStep.Content, steps, totalTokens, maxIterations);
    }

    // ── Multimodal chat (Anthropic Messages API) ───────────────────────────

    // Claude 3+ models on Bedrock read images.
    public bool SupportsVision => IsAvailable;

    private string ChatBody(IReadOnlyList<AiMessage> messages, AiChatOptions? options) =>
        JsonSerializer.Serialize(new
        {
            anthropic_version = "bedrock-2023-05-31",
            max_tokens = options?.MaxOutputTokens ?? _maxTokens,
            temperature = _temperature,
            system = string.Join("\n\n", messages.Where(m => m.Role == "system").Select(m => m.Text)),
            messages = AnthropicMessages(messages),
        });

    /// <summary>Anthropic wants strictly alternating user/assistant turns starting with user; adjacent same-role turns are merged.</summary>
    internal static List<object> AnthropicMessages(IReadOnlyList<AiMessage> messages)
    {
        var turns = new List<(string Role, List<object> Content)>();
        foreach (var m in messages.Where(m => m.Role != "system"))
        {
            var role = m.Role == "assistant" ? "assistant" : "user";
            var blocks = m.Parts.Select(p => p.IsImage
                ? (object)new { type = "image", source = new { type = "base64", media_type = p.MediaType ?? "image/jpeg", data = Convert.ToBase64String(p.Data!) } }
                : new { type = "text", text = p.Text ?? string.Empty }).ToList();
            if (turns.Count > 0 && turns[^1].Role == role) turns[^1].Content.AddRange(blocks);
            else turns.Add((role, blocks));
        }
        if (turns.Count == 0 || turns[0].Role != "user") turns.Insert(0, ("user", new List<object> { new { type = "text", text = "(start)" } }));
        return turns.Select(t => (object)new { role = t.Role, content = t.Content }).ToList();
    }

    public async Task<AiChatResult> CompleteChatAsync(IReadOnlyList<AiMessage> messages, AiChatOptions? options = null, CancellationToken ct = default)
    {
        if (!IsAvailable) throw new InvalidOperationException("Bedrock service is not available");
        var model = options?.Model ?? _defaultModel;
        var response = await _bedrockClient.InvokeModelAsync(new InvokeModelRequest
        {
            ModelId = model,
            Body = new MemoryStream(Encoding.UTF8.GetBytes(ChatBody(messages, options))),
            ContentType = "application/json",
            Accept = "application/json",
        }, ct);
        using var reader = new StreamReader(response.Body);
        using var doc = JsonDocument.Parse(await reader.ReadToEndAsync(ct));
        return new AiChatResult(ReadText(doc.RootElement), ProviderName, model, ReadUsage(doc.RootElement));
    }

    public async IAsyncEnumerable<string> StreamChatAsync(IReadOnlyList<AiMessage> messages, AiChatOptions? options = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!IsAvailable) throw new InvalidOperationException("Bedrock service is not available");
        var response = await _bedrockClient.InvokeModelWithResponseStreamAsync(new InvokeModelWithResponseStreamRequest
        {
            ModelId = options?.Model ?? _defaultModel,
            Body = new MemoryStream(Encoding.UTF8.GetBytes(ChatBody(messages, options))),
            ContentType = "application/json",
            Accept = "application/json",
        }, ct);
        foreach (var chunk in ReadStream(response))
        {
            ct.ThrowIfCancellationRequested();
            yield return chunk;
        }
    }

    private static IEnumerable<string> ReadStream(InvokeModelWithResponseStreamResponse response)
    {
        foreach (var evt in response.Body)
        {
            if (evt is not PayloadPart payload) continue;
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(payload.Bytes.ToArray()));
            var root = doc.RootElement;
            if (root.TryGetProperty("type", out var typeEl) && typeEl.GetString() == "content_block_delta"
                && root.TryGetProperty("delta", out var delta) && delta.TryGetProperty("text", out var textEl)
                && textEl.GetString() is { Length: > 0 } chunk)
                yield return chunk;
        }
    }

    private static string ReadText(JsonElement root) =>
        root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array
            ? string.Concat(content.EnumerateArray()
                .Where(b => b.TryGetProperty("type", out var t) && t.GetString() == "text")
                .Select(b => b.GetProperty("text").GetString()))
            : string.Empty;

    private static int ReadUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage)) return 0;
        var total = 0;
        if (usage.TryGetProperty("input_tokens", out var i) && i.TryGetInt32(out var iv)) total += iv;
        if (usage.TryGetProperty("output_tokens", out var o) && o.TryGetInt32(out var ov)) total += ov;
        return total;
    }
}
