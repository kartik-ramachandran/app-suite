using AgentHub.Api.Data;
using AgentHub.Api.Models;

namespace AgentHub.Api.Services.Chat;

/// <summary>Turns chat messages that ask for a module (prompt, agent, persona, job) into that module.</summary>
public sealed class ChatCommandHandler
{
    private readonly PromptDbContext _db;

    public ChatCommandHandler(PromptDbContext db) => _db = db;

    /// <summary>
    /// Run "create a prompt/agent/persona/job…" requests directly instead of asking
    /// the model. Returns the reply, or null when the message is ordinary chat.
    /// </summary>
    public async Task<string?> TryHandleAsync(string message, string userId, CancellationToken ct)
    {
        var text = message.Trim();
        var lower = text.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(text) || !HasIntentWord(lower)) return null;

        // Messages built by the Agent Chat module forms carry a fixed prefix.
        // Route those by the module the user explicitly selected, before any
        // keyword guessing — "Create a prompt for notetaker ai agent" must
        // create a prompt, not an agent.
        if (lower.StartsWith("create a prompt for"))
            return await CreatePromptFromChat(text, userId, "Prompt", false, ct);
        if (lower.StartsWith("generate a media prompt for"))
            return await CreatePromptFromChat(text, userId, "Media Studio", false, ct);
        if (lower.StartsWith("create an agent for"))
            return await CreateAgentFromChat(text, userId, ct);
        if (lower.StartsWith("draft a persona for"))
            return await CreatePersonaFromChat(text, userId, ct);
        if (lower.StartsWith("create marketplace prompt for"))
            return await CreatePromptFromChat(text, userId, "Marketplace", true, ct);
        if (lower.StartsWith("schedule a job to"))
            return await CreateJobFromChat(text, userId, ct);
        if (lower.StartsWith("generate research brief about"))
            return await CreatePromptFromChat(text, userId, "Research", false, ct);

        if (HasAny(lower, "media", "image", "video", "voice", "dall-e", "midjourney", "stable diffusion", "script"))
            return await CreatePromptFromChat(text, userId, "Media Studio", false, ct);

        // "prompt" outranks "agent": an unprefixed message mentioning both
        // (e.g. "create a prompt for a notetaker agent") is a prompt request.
        if (HasAny(lower, "prompt", "prompts", "prompt builder", "template", "system prompt", "instruction", "variables"))
            return await CreatePromptFromChat(text, userId, "Prompt", false, ct);

        if (HasAny(lower, "agent", "agents", "autonomous", "assistant agent") &&
            !HasAny(lower, "agent chat", "chat agent"))
            return await CreateAgentFromChat(text, userId, ct);

        if (HasAny(lower, "persona", "personas", "personality", "tone", "character", "voice"))
            return await CreatePersonaFromChat(text, userId, ct);

        if (HasAny(lower, "marketplace", "public prompt", "publish", "listing", "community prompt"))
            return await CreatePromptFromChat(text, userId, "Marketplace", true, ct);

        if (HasAny(lower, "job", "jobs", "schedule", "scheduled job", "automation"))
            return await CreateJobFromChat(text, userId, ct);

        if (HasAny(lower, "research", "brief", "scenario", "analysis", "forecast", "trend", "investigate"))
            return await CreatePromptFromChat(text, userId, "Research", false, ct);

        if (HasAny(lower, "calendar", "meeting", "agenda", "time block", "plan my day", "schedule"))
            return BuildBotLink("📅 Calendar Bot", "/bot-chat/calendar-bot", "Plan meetings, daily schedules, and time-blocked work sessions.");

        if (HasAny(lower, "bank statement", "receipt", "invoice", "cashflow", "loan", "balance sheet", "payslip", "tax return"))
            return BuildBotLink("💳 Finance Bots", "/bot-agents", "Analyse bank statements, receipts, invoices, loans, and tax documents with specialised finance bots.");

        if (HasAny(lower, "interview", "resume", "cv", "cover letter", "email reply", "job application"))
            return BuildBotLink("🎯 Career Bots", "/bot-agents", "Interview coaching, resume rewriting, and professional email replies.");

        if (HasAny(lower, "travel", "itinerary", "trip", "home improvement", "renovation", "work stress", "office politics", "decision clarity", "tenancy", "contract summary"))
            return BuildBotLink("✈️ Lifestyle Bots", "/bot-agents", "Travel planning, home improvement, legal summaries, and life clarity.");

        return null;
    }

    private async Task<string> CreateAgentFromChat(string text, string userId, CancellationToken ct)
    {
        var name = MakeTitle(text, "Agent");
        var useCase = SummarizeUseCase(text);
        var instructions = $"""
            You are {name}.

            Goal:
            {text}

            What you are good for:
            - Understand incoming requests and classify intent, urgency, required context, and next action.
            - Ask concise clarifying questions when the user's goal or required inputs are incomplete.
            - Produce structured, actionable outputs that can be reviewed, handed off, or run again.
            - Keep decisions explainable by showing key assumptions, confidence, and recommended follow-up.

            Operating instructions:
            - Start by restating the task in one sentence.
            - Identify missing inputs before taking action.
            - Use available tools only when they directly support the user's goal.
            - Return results in a predictable structure with summary, details, risks, and next action.
            - Escalate when approval is required, the task is outside scope, or the request touches sensitive data.
            """.Trim();
        var agent = new Agent
        {
            UserId = userId,
            Name = name,
            Description = $"{useCase} Created from Agent Chat: {text[..Math.Min(text.Length, 220)]}",
            Instructions = instructions,
            Model = "gpt-4o",
            EnabledTools = "[]",
            ToolPermissions = "{}",
            InputSchemaJson = "[{\"name\":\"input\",\"type\":\"string\",\"required\":true}]",
            MemoryConfigJson = "{\"mode\":\"session\",\"writeBack\":true}",
            GuardrailsJson = "{\"blockedTopics\":[],\"piiPolicy\":\"warn\"}",
            OutputSchemaJson = "{\"type\":\"string\"}",
            KnowledgeSourcesJson = "[]",
            IntegrationActionsJson = "[]",
            ModelRoutingJson = "{\"mode\":\"single\",\"models\":[\"gpt-4o\"]}",
            BenchmarkConfigJson = "{\"enabled\":false}",
            GovernanceJson = "{\"approvalMode\":\"none\",\"citationRequired\":false}",
            FallbackBehavior = "Ask a clarifying question when the request is ambiguous.",
            EscalationRules = "Escalate when approval is required or the request falls outside configured guardrails.",
            Temperature = 0.7f,
            MaxIterations = 5,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.Agents.Add(agent);
        await _db.SaveChangesAsync(ct);
        return $"""
            ## Agent created

            Created **{agent.Name}** as a starter agent blueprint.

            - Module: [Agents](/agents)
            - Good for: {useCase}

            **Blueprint instructions**

            ```text
            {agent.Instructions}
            ```

            **Next step:** open Agents to add tools, permissions, knowledge sources, and approval rules.
            """;
    }

    private async Task<string> CreateJobFromChat(string text, string userId, CancellationToken ct)
    {
        var job = new ScheduledJob
        {
            UserId = userId,
            Name = MakeTitle(text, "Scheduled Job"),
            AgentType = "prompt",
            Input = text,
            Schedule = HasAny(text.ToLowerInvariant(), "weekly") ? "weekly" : HasAny(text.ToLowerInvariant(), "monthly") ? "monthly" : "daily",
            Hour = 9,
            DayOfWeek = 1,
            DayOfMonth = 1,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        job.NextRunAt = JobSchedulerService.CalculateNextRun(job);
        _db.ScheduledJobs.Add(job);
        await _db.SaveChangesAsync(ct);
        return $"""
            ## Job created

            Created **{job.Name}** as a `{job.Schedule}` scheduled job.

            - Module: [Jobs](/jobs)
            - Good for: running repeatable AI work without manually starting it each time
            - Schedule: `{job.Schedule}` at `{job.Hour:00}:00`
            - Next run: `{job.NextRunAt?.ToString("u") ?? "not scheduled"}`

            **Job input**

            ```text
            {job.Input}
            ```

            **Next step:** open Jobs to adjust cadence, delivery, source prompt or chain, and run history.
            """;
    }

    private async Task<string> CreatePersonaFromChat(string text, string userId, CancellationToken ct)
    {
        var persona = new Persona
        {
            UserId = userId,
            Name = MakeTitle(text, "Persona"),
            Description = $"Created from Agent Chat: {text[..Math.Min(text.Length, 220)]}",
            SystemPrompt = $"You are a persona created for this goal:\n\n{text}\n\nMaintain a consistent tone, explain assumptions, and provide useful structured answers.",
            Tone = "Helpful, concise, professional",
            Expertise = "AI productivity and prompt workflows",
            Category = "Agent Chat",
            Icon = "bi-person-badge",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.Personas.Add(persona);
        await _db.SaveChangesAsync(ct);
        return $"""
            ## Persona created

            Created **{persona.Name}** as a reusable persona.

            - Module: [Personas](/personas)
            - Good for: giving prompts a consistent role, tone, expertise, and response style
            - Tone: {persona.Tone}
            - Expertise: {persona.Expertise}

            **System prompt**

            ```text
            {persona.SystemPrompt}
            ```

            **Next step:** open Personas to refine constraints, traits, examples, target audience, and public visibility.
            """;
    }

    private async Task<string> CreatePromptFromChat(string text, string userId, string category, bool isPublic, CancellationToken ct)
    {
        var prompt = new Prompt
        {
            UserId = userId,
            Name = MakeTitle(text, category),
            Description = $"Created from Agent Chat for {category}.",
            Category = category,
            Content = BuildModulePrompt(category, text),
            IsTemplate = true,
            IsPublic = isPublic,
            ApprovalStatus = isPublic ? "pending" : "draft",
            RequiresApproval = isPublic,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.Prompts.Add(prompt);
        await _db.SaveChangesAsync(ct);

        var moduleLink = category == "Marketplace" ? "/marketplace" : category == "Media Studio" ? $"/media-studio?load={prompt.Id}&category={Uri.EscapeDataString(category)}" : category == "Research" ? "/research" : "/prompts";
        return $"""
            ## {category} draft created

            Created **{prompt.Name}** as a {(isPublic ? "public marketplace prompt pending approval" : "draft prompt")}.

            - Module: [{category}]({moduleLink})
            - Good for: {DescribePromptCategory(category, isPublic)}

            **Draft content**

            ```text
            {prompt.Content}
            ```

            **Next step:** open the module to refine variables, test the output, and publish or run when ready.
            """;
    }

    private static string BuildModulePrompt(string category, string text) => category switch
    {
        "Media Studio" => $"Create a polished media prompt from this request:\n\n{text}\n\nInclude subject, style, mood, composition, constraints, and platform-specific notes.",
        "Research" => $"Research scenario:\n\n{text}\n\nAnalyse across short, medium, and long-term horizons. Include drivers, risks, assumptions, and recommended follow-up questions.",
        _ => $"Prompt template request:\n\n{text}\n\nReturn a reusable, high-quality prompt with variables, constraints, and expected output format."
    };

    private static string DescribePromptCategory(string category, bool isPublic) => category switch
    {
        "Media Studio" => "turning a creative request into a reusable image, video, voice, or script prompt with style and production constraints",
        "Research" => "turning a topic into a structured research scenario with horizons, assumptions, risks, and follow-up questions",
        "Marketplace" when isPublic => "preparing a reusable community prompt listing that can be reviewed before publication",
        "Prompt" => "capturing a reusable prompt template that can be edited, tested, and reused from the prompt library",
        _ => "capturing reusable AI instructions that can be edited, tested, and reused"
    };

    private static string BuildBotLink(string title, string path, string description) =>
        $"""
        ## {title}

        {description}

        **Open:** [{path}]({path})

        Or tell me more about what you need, and I can help directly here in this chat.
        """;

    // Module-form messages append "Persona lens: …" and "Focus on these goals: …"
    // sections; those belong in the saved content, never in titles or summaries.
    private static string StripFormAppendices(string text)
    {
        foreach (var marker in new[] { "\n\nPersona lens:", "\n\nFocus on these goals:" })
        {
            var idx = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) text = text[..idx];
        }
        return text.Trim();
    }

    private static string SummarizeUseCase(string text)
    {
        var cleaned = System.Text.RegularExpressions.Regex.Replace(StripFormAppendices(text), @"\s+", " ").Trim();
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"^(show|select|choose|pick|list|configure|run|schedule|generate|create|draft|prepare|produce|make|need|want)\s+(an?|the)?\s*", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        if (string.IsNullOrWhiteSpace(cleaned))
            return "handling a focused AI workflow with structured decisions, clear outputs, and safe handoff";

        return cleaned.Length <= 140
            ? cleaned
            : cleaned[..140] + "...";
    }

    private static bool HasIntentWord(string lower) =>
        HasAny(lower, "show", "select", "choose", "pick", "list", "configure", "run", "schedule", "generate", "create", "draft", "prepare", "produce", "make", "need", "want");

    private static bool HasAny(string lower, params string[] terms) =>
        terms.Any(term => lower.Contains(term, StringComparison.OrdinalIgnoreCase));

    private static string MakeTitle(string text, string fallback)
    {
        var cleaned = System.Text.RegularExpressions.Regex.Replace(StripFormAppendices(text), @"\s+", " ").Trim();
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"^(show|select|choose|pick|list|configure|run|schedule|generate|create|draft|prepare|produce|make|need|want)\s+(an?|the)?\s*", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"^(media prompt|marketplace prompt|research brief|prompt|agent|persona|job)s?\s+(for|about|to)\s+(an?|the)?\s*", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = fallback;
        return cleaned.Length <= 72 ? cleaned : cleaned[..72] + "…";
    }
}
