using System.Text.Json;

namespace StudyManager.Api.Services;

/// <summary>A generated study document: its title and the canonical JSON the viewer renders.</summary>
public sealed record StudyDocument(string Title, string Json);
public sealed record StudyPackItem(string StyleId, string Title, string Json);
public sealed record StudyArticle(string Title, string Markdown);
public sealed record StudyDeck(string Title, string Subtitle, List<object> Slides);

/// <summary>
/// Study Studio's AI work: study documents, topics and recall packs from a book,
/// researched articles, decks, and goal/visual suggestions. Holds the prompts and
/// validates the replies; it does no storage and knows nothing about HTTP.
/// Methods return null when the model's reply is unusable.
/// </summary>
public sealed class StudyDesigner
{
    private readonly AzureVisionService _ai;
    private readonly WebSearchService _search;
    private readonly ILogger<StudyDesigner> _logger;

    public StudyDesigner(AzureVisionService ai, WebSearchService search, ILogger<StudyDesigner> logger)
    {
        _ai = ai;
        _search = search;
        _logger = logger;
    }

    public bool IsAvailable => _ai.IsTextAvailable;

    // ── One document in a chosen style ──────────────────────────────────────

    /// <param name="topic">Trimmed topic, when there is one.</param>
    /// <param name="content">Trimmed, length-capped source material, when there is any.</param>
    public async Task<StudyDocument?> GenerateAsync(StudyStyle style, StudyGenerateRequest req, string? topic, string? content, CancellationToken ct = default)
    {
        var level = (req.Level ?? "").Trim().ToLowerInvariant() switch
        {
            "school" => "a secondary-school student",
            "professional" => "a busy professional upskilling",
            _ => "a university student",
        };

        var intent = req.Intent?.Trim();
        if (intent is { Length: > 300 }) intent = intent[..300];

        var tone = (req.Tone ?? "").Trim().ToLowerInvariant() switch
        {
            "casual" => "relaxed, friendly and conversational",
            "sketch" => "loose whiteboard style — short punchy phrases, like quick marker notes",
            "playful" => "vivid, energetic and playful (while staying accurate)",
            "academic" => "precise and academic, with correct formal terminology",
            "professional" => "polished, concise and businesslike",
            _ => null,
        };

        var system =
            "You are an expert learning designer creating study material for " + level + ". " +
            "Be accurate, specific and information-dense — every item must teach something real; never pad. " +
            (tone == null ? "" : "TONE: write every label and sentence in a " + tone + " voice. ") +
            (string.IsNullOrEmpty(intent) ? "" :
                "THE LEARNER'S STATED GOAL (prioritise whatever serves it): \"" + intent + "\". ") +
            "STYLE BRIEF: " + style.Instructions + "\n\n" +
            "OUTPUT FORMAT: Return ONLY a minified JSON object with EXACTLY this shape:\n" +
            ArchetypeSchema(style.Archetype) +
            "\nNo commentary, no markdown fences. All strings plain text (no markdown) except '**' item-prefixes where the brief allows.";

        var user = !string.IsNullOrEmpty(content)
            ? (string.IsNullOrEmpty(topic) ? "" : $"Topic: {topic}\n\n") + "Create it from THIS source material (stay faithful to it):\n\n" + content
            : $"Topic to teach: {topic}";

        // Topic mode: ground the material with live web results so facts, figures
        // and recent developments are current — the model's cutoff isn't.
        if (string.IsNullOrEmpty(content) && req.UseWebSearch)
        {
            try
            {
                var webContext = await _search.SearchAsync($"{topic} explained key facts", 6);
                if (!string.IsNullOrWhiteSpace(webContext) && !webContext.StartsWith("No results"))
                {
                    user += "\n\nLIVE WEB CONTEXT (use to keep facts, figures and recent developments accurate; " +
                            "ignore anything irrelevant; do NOT put URLs in the output):\n\n" + Truncate(webContext, 8000);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Study web search failed — generating without web context");
            }
        }
        var raw = await _ai.CompleteTextAsync(system, user, maxTokens: 7000, ct);
        var json = ParseObject(raw);
        if (json == null) return null;

        // Persist presentation choices inside the doc so history redraws it the same way.
        var toneKey = tone != null ? (req.Tone ?? "").Trim().ToLowerInvariant() : null;
        if ((style.Archetype == "mindmap" && req.Look is "creative" or "clean" or "interactive") || toneKey != null)
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(json)!;
            if (style.Archetype == "mindmap" && req.Look is "creative" or "clean" or "interactive") node["look"] = req.Look;
            if (toneKey != null) node["tone"] = toneKey;
            json = node.ToJsonString();
        }

        return new StudyDocument(TitleOf(json) ?? topic ?? style.Label, json);
    }

    // ── From an uploaded book ───────────────────────────────────────────────

    /// <summary>Self-contained study topics in the "notes" shape. Empty when none could be read.</summary>
    public async Task<List<StudyDocument>> TopicsFromBookAsync(string bookText, CancellationToken ct = default)
    {
        var system =
            "You are an expert learning designer. The user uploaded a study/exam guide; break it into " +
            "self-contained study topics a learner would revise separately — one per chapter or major theme, " +
            "4 to 10 of them. Stay faithful to the book: teach what IT teaches, never pad with outside filler. " +
            "Every item must carry a real fact, definition, formula, date or distinction from the text. " +
            "OUTPUT FORMAT: Return ONLY minified JSON with EXACTLY this shape:\n" +
            "{\"topics\":[{\"title\":string (the topic, specific, max 60 chars)," +
            "\"sections\":[{\"heading\":string,\"cue\":string (short margin keyword/question),\"items\":string[]}]," +
            "\"summary\":string (2-3 sentences)}]}\n" +
            "No commentary, no markdown fences. All strings plain text.";
        return ParseTopics(await _ai.CompleteTextAsync(system, "THE BOOK TEXT:\n\n" + bookText, maxTokens: 7000, ct));
    }

    /// <summary>
    /// The recall half of a study pack for one topic: flashcards, a practice
    /// quiz, and a diagram when the topic has real structure. Built FROM the
    /// notes doc (not the raw book text) so pack and notes can never disagree
    /// about a fact. Every doc goes through the same ParseObject gate as
    /// generated docs; anything unusable is dropped, never stored broken.
    /// </summary>
    public async Task<List<StudyPackItem>> BuildCramPackAsync(
        string topicTitle, string notesJson, CancellationToken ct)
    {
        var results = new List<StudyPackItem>();

        var system =
            "You are an expert learning designer building recall material from study notes. " +
            "Use ONLY facts present in the notes — invent nothing. " +
            "OUTPUT FORMAT: Return ONLY minified JSON with EXACTLY this shape:\n" +
            "{\"cards\":[{\"front\":string (a question or prompt),\"back\":string (the answer)}] (8-14 of them)," +
            "\"quiz\":[{\"q\":string,\"options\":string[] (4 options, or empty for fill-in-the-blank),\"answer\":string,\"explain\":string}] (5-8 of them)," +
            "\"mermaid\":string (a valid mermaid flowchart/graph capturing the topic's structure, e.g. 'graph TD; A-->B;' — or \"\" when the topic has no real structure to draw)}\n" +
            "Mermaid rules: node labels in square brackets, no parentheses inside labels, \\n for line breaks. " +
            "No commentary, no markdown fences.";

        string raw;
        try
        {
            raw = await _ai.CompleteTextAsync(system, "THE NOTES:\n\n" + notesJson, maxTokens: 4000, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Cram pass failed for topic {Topic}; keeping notes only", topicTitle);
            return results;
        }

        try
        {
            var start = raw.IndexOf('{');
            var end = raw.LastIndexOf('}');
            if (start < 0 || end <= start) return results;
            using var doc = JsonDocument.Parse(Sanitize(raw.Substring(start, end - start + 1)), Lenient);
            var root = doc.RootElement;

            if (root.TryGetProperty("cards", out var cards)
                && cards.ValueKind == JsonValueKind.Array && cards.GetArrayLength() >= 3)
            {
                results.Add(new StudyPackItem("flashcards", $"{topicTitle} — flashcards",
                    JsonSerializer.Serialize(new { title = $"{topicTitle} — flashcards", cards })));
            }

            if (root.TryGetProperty("quiz", out var quiz)
                && quiz.ValueKind == JsonValueKind.Array && quiz.GetArrayLength() >= 3)
            {
                results.Add(new StudyPackItem("quiz", $"{topicTitle} — practice quiz",
                    JsonSerializer.Serialize(new { title = $"{topicTitle} — practice quiz", questions = quiz })));
            }

            if (root.TryGetProperty("mermaid", out var mermaid)
                && mermaid.ValueKind == JsonValueKind.String
                && mermaid.GetString() is { Length: > 20 } code)
            {
                results.Add(new StudyPackItem("flowchart", $"{topicTitle} — diagram",
                    JsonSerializer.Serialize(new { title = $"{topicTitle} — diagram", mermaid = code })));
            }
        }
        catch (JsonException)
        {
            _logger.LogWarning("Cram reply for topic {Topic} did not parse; keeping notes only", topicTitle);
        }

        return results;
    }

    /// <summary>
    /// The model's topic list as (title, canonical notes-archetype JSON) pairs.
    /// Each topic is reshaped to the exact document the "notes" viewer renders,
    /// so an imported topic and a generated one are indistinguishable downstream.
    /// </summary>
    private static List<StudyDocument> ParseTopics(string raw)
    {
        var results = new List<StudyDocument>();
        if (string.IsNullOrWhiteSpace(raw)) return results;
        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        if (start < 0 || end <= start) return results;

        try
        {
            using var doc = JsonDocument.Parse(Sanitize(raw.Substring(start, end - start + 1)), Lenient);
            if (!doc.RootElement.TryGetProperty("topics", out var topics)
                || topics.ValueKind != JsonValueKind.Array)
            {
                return results;
            }

            foreach (var topic in topics.EnumerateArray())
            {
                if (!topic.TryGetProperty("title", out var t) || t.ValueKind != JsonValueKind.String) continue;
                var title = t.GetString()!.Trim();
                if (title.Length == 0 || !topic.TryGetProperty("sections", out var s)
                    || s.ValueKind != JsonValueKind.Array || s.GetArrayLength() == 0)
                {
                    continue;
                }

                var docJson = JsonSerializer.Serialize(new
                {
                    title,
                    sections = s,
                    summary = topic.TryGetProperty("summary", out var sm) && sm.ValueKind == JsonValueKind.String
                        ? sm.GetString() : "",
                });
                results.Add(new StudyDocument(title, docJson));
            }
        }
        catch (JsonException) { /* an unusable reply imports nothing */ }

        return results;
    }

    // ── Inkling: a researched article ───────────────────────────────────────

    public async Task<StudyArticle?> ComposeAsync(StudyComposeRequest req, string topic, CancellationToken ct = default)
    {
        var intent = req.Intent?.Trim();
        if (intent is { Length: > 300 }) intent = intent[..300];
        var tone = (req.Tone ?? "").Trim().ToLowerInvariant() switch
        {
            "casual" => "relaxed, friendly and conversational",
            "sketch" => "loose whiteboard style — direct and punchy",
            "playful" => "vivid, energetic and playful (while staying accurate)",
            "academic" => "precise and academic, with correct formal terminology",
            _ => "clear, polished and professional",
        };
        var level = (req.Level ?? "").Trim().ToLowerInvariant() switch
        {
            "school" => "a secondary-school student",
            "university" => "a university student",
            _ => "an intelligent general reader",
        };

        // Deep-ish research: two angles merged so the writing is grounded.
        var webContext = "";
        try
        {
            var a = await _search.SearchAsync(topic, 6);
            var b = await _search.SearchAsync($"{topic} explained in depth key concepts", 5);
            webContext = Truncate(a + "\n\n" + b, 9000);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Compose web search failed — writing from model knowledge");
        }

        var system =
            "You are an expert researcher and writer producing the definitive short explainer on a topic for " + level + ". " +
            "Write in a " + tone + " voice. " +
            (string.IsNullOrEmpty(intent) ? "" : "THE READER'S GOAL (prioritise it): \"" + intent + "\". ") +
            "Write 900-1300 words of Markdown: open with a strong one-paragraph overview (no heading), then 4-7 '## ' sections " +
            "with substantive paragraphs (occasional bullet lists are fine) covering how it works, concrete examples with real " +
            "numbers/names where they exist, comparisons or trade-offs, and common misconceptions or pitfalls. Every paragraph " +
            "must teach something specific — no filler, no generic advice. " +
            "OUTPUT FORMAT: Return ONLY minified JSON {\"title\": string, \"markdown\": string} with \\n escapes in the markdown. No fences.";

        var user = $"Topic: {topic}" + (string.IsNullOrEmpty(webContext) ? "" :
            "\n\nLIVE WEB CONTEXT (use for accuracy and freshness; ignore irrelevant results; do NOT cite URLs):\n\n" + webContext);
        var raw = await _ai.CompleteTextAsync(system, user, maxTokens: 7000, ct);
        var json = ParseObject(raw);
        if (json != null)
        {
            using var doc = JsonDocument.Parse(json);
            var markdown = Text(doc.RootElement, "markdown");
            if (!string.IsNullOrWhiteSpace(markdown))
                return new StudyArticle(TitleOf(json) ?? topic, markdown);
        }
        // Model wrote prose instead of JSON — salvage it as the document body.
        return raw.Trim().Length > 300 && !raw.TrimStart().StartsWith("{")
            ? new StudyArticle(topic, raw.Trim())
            : null;
    }

    // ── Inkling: a deck ─────────────────────────────────────────────────────

    /// <summary>Null when the reply didn't parse; a deck with no slides when nothing in it was usable.</summary>
    public async Task<StudyDeck?> DeckAsync(StudyDeckRequest req, string? topic, string? content, CancellationToken ct = default)
    {
        var count = Math.Clamp(req.Slides ?? 10, 5, 20);

        var intent = req.Intent?.Trim();
        if (intent is { Length: > 300 }) intent = intent[..300];

        var tone = (req.Tone ?? "").Trim().ToLowerInvariant() switch
        {
            "casual" => "relaxed and conversational",
            "sketch" => "loose whiteboard style — short punchy phrases",
            "playful" => "vivid and energetic (while staying accurate)",
            "academic" => "precise and academic, with correct formal terminology",
            _ => "clear, polished and businesslike",
        };
        var level = (req.Level ?? "").Trim().ToLowerInvariant() switch
        {
            "school" => "a secondary-school audience",
            "university" => "a university audience",
            _ => "an informed professional audience",
        };

        // Same grounding as the document path: a deck of stale facts is worse
        // than a document of them, because nobody fact-checks a slide.
        var webContext = "";
        if (string.IsNullOrEmpty(content) && !string.IsNullOrEmpty(topic))
        {
            try
            {
                var a = await _search.SearchAsync(topic, 6);
                var b = await _search.SearchAsync($"{topic} key facts figures examples", 5);
                webContext = Truncate(a + "\n\n" + b, 9000);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Deck web search failed — building from model knowledge");
            }
        }

        var styleMenu = string.Join(", ", StudyStyleCatalog.All
            .Where(x => VisualizableStyles.Contains(x.Id))
            .Select(x => x.Id));

        var system =
            "You are a senior presentation designer building a talk for " + level + ". " +
            "Write in a " + tone + " voice. " +
            (string.IsNullOrEmpty(intent) ? "" : "THE PRESENTER'S GOAL (prioritise it): \"" + intent + "\". ") +
            $"Produce exactly {count} content slides after the title slide. " +
            "RULES: each slide makes ONE point, stated in its title as a full claim, not a label like 'Overview'. " +
            "3-5 bullets per slide, each under 14 words, each carrying a specific fact, number, name or consequence — " +
            "never filler, never a bullet that only restates the title. Speaker notes are 2-3 full sentences the " +
            "presenter could say aloud. " +
            "For every slide also nominate the visual that would replace its bullets best: pick styleId from this list — " +
            styleMenu + " — and write a one-line brief of what that visual should show. If a slide is genuinely better " +
            "as words, set styleId to \"\". Aim for roughly half the slides nominating a visual. " +
            "OUTPUT FORMAT: Return ONLY minified JSON with EXACTLY this shape: " +
            "{\"title\":string,\"subtitle\":string,\"slides\":[{\"title\":string,\"bullets\":[string],\"notes\":string," +
            "\"visual\":{\"styleId\":string,\"brief\":string}}]}. No commentary, no markdown fences.";

        var user = !string.IsNullOrEmpty(content)
            ? (string.IsNullOrEmpty(topic) ? "" : $"Working title: {topic}\n\n") +
              "Build the deck from THIS material (stay faithful to it):\n\n" + content
            : $"Topic to present: {topic}" + (string.IsNullOrEmpty(webContext) ? "" :
                "\n\nLIVE WEB CONTEXT (use for accuracy and freshness; ignore irrelevant results; do NOT cite URLs):\n\n" + webContext);
        var json = ParseObject(await _ai.CompleteTextAsync(system, user, maxTokens: 8000, ct));
        return json == null ? null : ShapeDeck(json, topic);
    }

    /// <summary>
    /// Take only what we asked for. A model that invents a styleId, returns a
    /// bullet as a paragraph, or writes twelve of them should not reach the deck
    /// editor — the slide has no room for any of it.
    /// </summary>
    private static StudyDeck ShapeDeck(string json, string? fallbackTitle)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var slides = new List<object>();
        if (root.TryGetProperty("slides", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in arr.EnumerateArray())
            {
                var title = Text(s, "title");
                if (string.IsNullOrWhiteSpace(title)) continue;

                var bullets = new List<string>();
                if (s.TryGetProperty("bullets", out var b) && b.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in b.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String) continue;
                        var t = (item.GetString() ?? "").Trim();
                        if (t.Length == 0) continue;
                        bullets.Add(t.Length > 220 ? t[..220] : t);
                        if (bullets.Count == 6) break;
                    }
                }

                string styleId = "", brief = "";
                if (s.TryGetProperty("visual", out var v) && v.ValueKind == JsonValueKind.Object)
                {
                    styleId = Text(v, "styleId");
                    brief = Text(v, "brief");
                    if (!VisualizableStyles.Contains(styleId)) { styleId = ""; brief = ""; }
                }

                slides.Add(new
                {
                    title = title.Length > 160 ? title[..160] : title,
                    bullets,
                    notes = Text(s, "notes"),
                    visual = new { styleId, brief },
                });
                if (slides.Count == 20) break;
            }
        }

        var deckTitle = Text(root, "title");
        if (string.IsNullOrWhiteSpace(deckTitle)) deckTitle = fallbackTitle ?? "Untitled deck";
        return new StudyDeck(deckTitle, Text(root, "subtitle"), slides);
    }

    // ── Suggestions ─────────────────────────────────────────────────────────

    /// <summary>About a dozen short goals for a topic or text; a fixed set when the model gives none.</summary>
    public async Task<IReadOnlyList<string>> SuggestGoalsAsync(string source, IReadOnlyList<string> existing, CancellationToken ct = default)
    {
        var system =
            "You help someone decide what they want a generated visual or study artifact to achieve. " +
            "Based on the input, suggest 12 SHORT goal options (max 8 words each, action-oriented, SPECIFIC to this input — " +
            "e.g. 'Highlight the decision points', 'Make it exam-ready', 'Compare the two approaches', 'Focus on the risks'). " +
            (existing.Count > 0 ? "Do NOT repeat any of these already-shown goals: " + string.Join(" | ", existing) + ". " : "") +
            "Return ONLY minified JSON: {\"goals\": string[]}. No commentary.";
        try
        {
            var json = ParseObject(await _ai.CompleteTextAsync(system, source, maxTokens: 600, ct));
            if (json != null)
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("goals", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    var goals = arr.EnumerateArray()
                        .Where(g => g.ValueKind == JsonValueKind.String)
                        .Select(g => g.GetString()!.Trim())
                        .Where(g => g.Length is > 0 and <= 80)
                        .Take(12)
                        .ToList();
                    if (goals.Count > 0) return goals;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "suggest-goals failed — returning defaults");
        }
        return new[]
        {
            "Keep it simple and scannable", "Highlight the key decisions", "Make it presentation-ready",
            "Focus on what beginners miss", "Show how the pieces connect", "Make it exam-ready",
        };
    }

    /// <summary>Diagram-capable styles the suggester may recommend for a text selection.</summary>
    private static readonly string[] VisualizableStyles =
    {
        "mind-map", "concept-map", "flowchart", "timeline", "venn", "matrix", "infographic",
        "sticky-board", "cheat-sheet", "learning-roadmap", "sequence-diagram", "swimlane",
        "class-diagram", "er-diagram", "state-machine", "architecture", "user-journey", "gantt", "git-flow",
        "cycle", "hierarchy", "pyramid", "funnel", "cause-effect", "decision-tree",
        "relationship-map", "process-steps", "swot", "pros-cons", "kpi-dashboard", "stakeholder-map",
    };

    /// <summary>The visual formats that fit a piece of text best, best first; a fixed set when the model gives none.</summary>
    public async Task<List<object>> SuggestVisualsAsync(string text, CancellationToken ct = default)
    {
        var menu = string.Join("\n", StudyStyleCatalog.All
            .Where(s => VisualizableStyles.Contains(s.Id))
            .Select(s => $"- {s.Id}: {s.Blurb}"));

        var system =
            "You match a piece of text to the visual formats that would represent it best. Available formats:\n" + menu +
            "\n\nPick exactly 6 formats whose structure genuinely fits the text's content (processes → flowchart/swimlane/process-steps, " +
            "comparisons → venn/matrix/pros-cons, repeating systems → cycle, causes → cause-effect, strategy → swot, " +
            "sequences/history → timeline, components → mind-map/architecture/hierarchy, data models → er-diagram, etc.). " +
            "Rank best first. Return ONLY minified JSON: {\"suggestions\":[{\"styleId\": string (one of the ids above), " +
            "\"reason\": string (max 8 words, e.g. 'step-by-step process with decisions')}]}. No commentary.";
        try
        {
            var json = ParseObject(await _ai.CompleteTextAsync(system, text, maxTokens: 400, ct));
            if (json == null) return FallbackSuggestions();

            using var doc = JsonDocument.Parse(json);
            var list = new List<object>();
            if (doc.RootElement.TryGetProperty("suggestions", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in arr.EnumerateArray())
                {
                    var id = Text(s, "styleId");
                    if (!VisualizableStyles.Contains(id)) continue;
                    list.Add(new { styleId = id, reason = Text(s, "reason") });
                    if (list.Count == 6) break;
                }
            }
            return list.Count > 0 ? list : FallbackSuggestions();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "suggest-visuals failed — returning defaults");
            return FallbackSuggestions();
        }
    }

    private static List<object> FallbackSuggestions() => new()
    {
        new { styleId = "mind-map", reason = "key ideas at a glance" },
        new { styleId = "flowchart", reason = "as a process" },
        new { styleId = "cycle", reason = "as a repeating loop" },
        new { styleId = "cause-effect", reason = "causes leading to outcomes" },
        new { styleId = "sticky-board", reason = "one idea per note" },
        new { styleId = "timeline", reason = "in sequence" },
    };

    // ── Reply parsing ───────────────────────────────────────────────────────

    private static string ArchetypeSchema(string archetype) => archetype switch
    {
        "notes" => "{\"title\": string, \"sections\": [{\"heading\": string, \"cue\": string (short margin keyword/question), \"items\": string[]}], \"summary\": string}",
        "board" => "{\"title\": string, \"notes\": [{\"text\": string, \"color\": \"yellow\"|\"pink\"|\"blue\"|\"green\"|\"orange\"}]}",
        "sheet" => "{\"title\": string, \"boxes\": [{\"heading\": string, \"items\": string[]}]}",
        "diagram" => "{\"title\": string, \"mermaid\": string (valid mermaid code as instructed, with \\n newlines)}",
        "mindmap" => "{\"title\": string, \"root\": string (2-4 words), \"branches\": [{\"label\": string, \"children\": [{\"label\": string, \"subitems\": string[] (empty array if none)}]}]}",
        "timeline" => "{\"title\": string, \"events\": [{\"label\": string (date or stage), \"heading\": string, \"detail\": string}]}",
        "venn" => "{\"title\": string, \"aLabel\": string, \"bLabel\": string, \"aOnly\": string[], \"bOnly\": string[], \"shared\": string[]}",
        "matrix" => "{\"title\": string, \"columns\": string[], \"rows\": [{\"label\": string, \"cells\": string[] (same length as columns)}]}",
        "cards" => "{\"title\": string, \"cards\": [{\"front\": string, \"back\": string}]}",
        "worksheet" => "{\"title\": string, \"questions\": [{\"q\": string, \"options\": string[] (empty for fill-in-the-blank), \"answer\": string, \"explain\": string}]}",
        _ => "{\"title\": string, \"sections\": [{\"heading\": string, \"items\": string[]}]}",
    };

    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>Extract, sanitize, and validate the model's JSON object; returns canonical JSON or null.</summary>
    internal static string? ParseObject(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        var json = raw.Substring(start, end - start + 1);

        foreach (var candidate in new[] { json, Sanitize(json) })
        {
            try
            {
                using var doc = JsonDocument.Parse(candidate, Lenient);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
                // Canonicalize so stored JSON is always strictly valid.
                return JsonSerializer.Serialize(doc.RootElement);
            }
            catch (JsonException) { /* next candidate */ }
        }
        return null;
    }

    private static string Sanitize(string json)
    {
        var sb = new System.Text.StringBuilder(json.Length);
        foreach (var ch in json)
        {
            if (ch == '“' || ch == '”') sb.Append('"');
            else if (ch == '‘' || ch == '’') sb.Append('\'');
            else if (ch == '\n' || ch == '\r' || ch == '\t') sb.Append(' ');
            else if (ch < ' ') sb.Append(' ');
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    private static string? TitleOf(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
    }

    private static string Text(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

    internal static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
