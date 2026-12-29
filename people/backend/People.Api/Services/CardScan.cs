using System.Text.Json;
using People.Api.Models;

namespace People.Api.Services;

/// <summary>
/// Reads a business card from a photo with the app's AI client (the prompt is
/// Card Scanner's). The photo is analysed in memory and never stored; the result
/// comes back for the person to check before anything is saved.
/// </summary>
public sealed class CardScan
{
    /// <summary>Largest photo accepted, as base64 text (about 2.2 MB of image; the page shrinks photos first).</summary>
    public const int MaxImageChars = 3_000_000;
    private static readonly string[] ImageTypes = ["image/jpeg", "image/png", "image/webp"];

    private const string Prompt = @"You extract contact details from a photo of a business card. Return ONLY JSON (no fences):
{
  ""name"": ""full name"",
  ""title"": ""job title"",
  ""company"": ""company name"",
  ""phone"": ""primary phone"",
  ""mobile"": ""mobile if separate"",
  ""email"": ""email"",
  ""website"": ""website"",
  ""address"": ""postal address on one line""
}
Use empty strings for anything not present. If it isn't a business card, return {""error"":""not-card""}.";

    private readonly AiClient _ai;
    public CardScan(AiClient ai) => _ai = ai;

    public bool IsAvailable => _ai.IsAvailable;

    /// <summary>Checks the upload; returns a message for the person when it isn't a usable photo.</summary>
    public static string? Check(string? imageData)
    {
        if (string.IsNullOrWhiteSpace(imageData)) return "Add a photo of the business card.";
        if (imageData.Length > MaxImageChars) return "That photo is too large. Try a smaller one.";
        if (imageData.StartsWith("data:", StringComparison.Ordinal))
        {
            var semi = imageData.IndexOf(';');
            var mime = semi > 5 ? imageData[5..semi] : "";
            if (!ImageTypes.Contains(mime) || !imageData.Contains(";base64,", StringComparison.Ordinal)) return "Use a JPEG, PNG or WebP photo.";
        }
        var data = imageData.Contains(',') ? imageData[(imageData.IndexOf(',') + 1)..] : imageData;
        Span<byte> probe = new byte[Math.Min(data.Length, MaxImageChars)];
        return Convert.TryFromBase64String(data, probe, out _) ? null : "That photo couldn't be read.";
    }

    /// <summary>The card's fields, or null when the photo isn't a business card.</summary>
    public async Task<CardContactInput?> ReadAsync(string imageData)
    {
        var raw = await _ai.AnalyzeAsync(imageData, Prompt, "Extract the contact details from this business card.", 500);
        return ParseReply(raw);
    }

    /// <summary>The model's JSON reply (fences and chatter around it tolerated) as card fields; null for "not a card".</summary>
    public static CardContactInput? ParseReply(string raw)
    {
        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        if (start < 0 || end <= start) throw new FormatException("No JSON in the reply.");
        using var doc = JsonDocument.Parse(raw[start..(end + 1)]);
        var r = doc.RootElement;
        if (r.TryGetProperty("error", out var er) && er.GetString() == "not-card") return null;
        string? S(string p) => r.TryGetProperty(p, out var el) && el.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(el.GetString())
            ? Trim(el.GetString()!) : null;
        return new CardContactInput
        {
            Name = S("name"), Title = S("title"), Company = S("company"), Phone = S("phone"), Mobile = S("mobile"),
            Email = S("email"), Website = S("website"), Address = S("address"),
        };
    }

    private static string Trim(string s) { s = s.Trim(); return s.Length > 300 ? s[..300] : s; }
}
