namespace InteractionIntel.Api.Services;

public class StudyGenerateRequest
{
    public string? StyleId { get; set; }
    /// <summary>Topic mode: the subject to teach (the AI supplies the content).</summary>
    public string? Topic { get; set; }
    /// <summary>Source mode: the user's own notes/report text to transform.</summary>
    public string? Content { get; set; }
    /// <summary>Optional audience hint: school | university | professional.</summary>
    public string? Level { get; set; }
    /// <summary>Topic mode only: ground the material with a live web search (default true).</summary>
    public bool UseWebSearch { get; set; } = true;
    /// <summary>Optional learner goal, e.g. "pass Friday's exam" — prioritised across the output.</summary>
    public string? Intent { get; set; }
    /// <summary>Mind maps only: visual style — "creative" | "clean" | null (surprise).</summary>
    public string? Look { get; set; }
    /// <summary>Voice: professional | casual | playful | academic.</summary>
    public string? Tone { get; set; }
}

public class StudyComposeRequest
{
    public string? Topic { get; set; }
    public string? Intent { get; set; }
    public string? Tone { get; set; }
    public string? Level { get; set; }
}

public class StudyDeckRequest
{
    public string? Topic { get; set; }
    /// <summary>Own material to turn into slides, instead of researching a topic.</summary>
    public string? Content { get; set; }
    public string? Intent { get; set; }
    public string? Tone { get; set; }
    public string? Level { get; set; }
    /// <summary>How many content slides to aim for. Clamped to 5-20.</summary>
    public int? Slides { get; set; }
}

public class SaveInklingRequest
{
    public int? Id { get; set; }
    public string? Title { get; set; }
    /// <summary>Serialized document: {blocks: string[], visuals: {blockIdx: StudyDoc[]}, tone}.</summary>
    public string? Content { get; set; }
}

public class SuggestGoalsRequest
{
    public string? Topic { get; set; }
    public string? Content { get; set; }
    public List<string>? Existing { get; set; }
}

public class SuggestVisualsRequest { public string? Text { get; set; } }

public class SaveReviewRequest
{
    /// <summary>Serialized {items: {cardKey: {e, i, r, due}}} — the SM-2 state per card.</summary>
    public string? StateJson { get; set; }
    /// <summary>Earliest next-due timestamp (ISO), for cheap "what's due" ordering.</summary>
    public string? DueAt { get; set; }
}
