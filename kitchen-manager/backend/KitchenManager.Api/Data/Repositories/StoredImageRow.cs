namespace KitchenManager.Api.Data.Repositories;

/// <summary>A photo stored as a data URI in a text column, and who owns it.</summary>
public sealed class StoredImageRow
{
    public string UserId { get; set; } = "";
    public string? ImageData { get; set; }
}
