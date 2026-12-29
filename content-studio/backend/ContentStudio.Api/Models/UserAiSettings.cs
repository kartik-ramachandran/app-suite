using System.Text.Json.Serialization;

namespace ContentStudio.Api.Models;

/// <summary>
/// A user's own AI provider. The keys are encrypted at rest: read and write them
/// through <see cref="Services.UserAiSettingsStore"/>, never the DbSet.
/// </summary>
public class UserAiSettings
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Provider { get; set; } = "platform"; // platform | openai | azureopenai | bedrock
    public string? ModelId { get; set; }
    [JsonIgnore] public string? OpenAiKey { get; set; }
    public string? AzureOpenAiEndpoint { get; set; }
    [JsonIgnore] public string? AzureOpenAiKey { get; set; }
    public string? AzureOpenAiDeployment { get; set; }
    [JsonIgnore] public string? BedrockAccessKey { get; set; }
    [JsonIgnore] public string? BedrockSecretKey { get; set; }
    public string? BedrockRegion { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public User? User { get; set; }
}
