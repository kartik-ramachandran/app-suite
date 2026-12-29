namespace ContentStudio.Api.Controllers;

// DTOs for public library
public class PublicPromptDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string? Category { get; set; }
    public string? Description { get; set; }
    public bool IsTemplate { get; set; }
    public int UsageCount { get; set; }
    public int LikeCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? Difficulty { get; set; }
    public string AuthorName { get; set; } = string.Empty;
    public string? AuthorPicture { get; set; }
}

public record BulkOperationRequest(List<string> Ids);

public record PersonaSuggestionRequest(string Intent, string? Style = null, string? Category = null);
public record PromptPersonaSuggestion(string Id, string Title, string Category, string Description, string SystemPrompt);
public record PersonaSuggestionResult(List<PromptPersonaSuggestion> Personas);
public record GenerateSuggestionsRequest(string Intent, string? Style = null, string? Category = null, int? PersonaId = null, string? Mode = null, string? PersonaInstruction = null);
public record GeneratePromptRequest(string Intent, List<string> SelectedGoals, string? AdditionalContext, string? Style = null, int? PersonaId = null, string? Language = null, string? PersonaInstruction = null);
public record GenerateRefinementsRequest(string CurrentPrompt);
public record RefinePromptRequest(string CurrentPrompt, List<string> SelectedRefinements, string? AdditionalContext, string? Style = null, int? PersonaId = null, string? PersonaInstruction = null);
public record QuickRefineRequest(string CurrentPrompt, string RefinementType, string Instruction, string? Style = null);
public record ImportFromConversationRequest(string ConversationText);
