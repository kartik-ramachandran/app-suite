namespace ContractExplainer.Api.Models;

public class User
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Email { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? PasswordHash { get; set; }
    public string? ProfilePicture { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastLoginAt { get; set; }
    /// <summary>False = disabled: can't sign in, and existing sessions stop working.</summary>
    public bool IsActive { get; set; } = true;
    /// <summary>Carried in every token as "tv"; bumping it ends every session issued before.</summary>
    public int TokenVersion { get; set; }
    public string Language { get; set; } = "en";
}
