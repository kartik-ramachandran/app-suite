using System.Text.Json;
using HomeGarage.Api.Services;

namespace HomeGarage.Api.Features;

/// <summary>What a photographed vehicle document says. A suggestion for the user to confirm; never saved as is.</summary>
public sealed record VehicleDocumentScan(
    string DocumentType, string? Plate, string? Make, string? Model, int? Year, string? Vin,
    string? RegistrationExpiry, string? InspectionExpiry, string? InsuranceRenewal, string? Insurer,
    string? ServiceDate, int? Odometer, string? WorkDone, double? Cost, string? Currency, string? Garage);

internal static class HomeLogScan
{
    public static string Prompt(string today) => $@"You read a photo of a vehicle document: a registration certificate or label, an inspection certificate (WOF, MOT, TÜV, roadworthy…), an insurance renewal, or a service invoice. Today is {today}.
Copy only what the document actually shows. Never guess or infer a value that isn't printed. Return ONLY JSON (no fences):
{{ ""documentType"": ""registration | inspection | insurance | service | other"", ""plate"": """", ""make"": """", ""model"": """", ""year"": null,
  ""vin"": """", ""registrationExpiry"": ""yyyy-MM-dd or empty"", ""inspectionExpiry"": ""yyyy-MM-dd or empty"", ""insuranceRenewal"": ""yyyy-MM-dd or empty"",
  ""insurer"": """", ""serviceDate"": ""yyyy-MM-dd or empty"", ""odometer"": null, ""workDone"": ""short summary of the work listed"",
  ""cost"": null, ""currency"": ""ISO code like NZD"", ""garage"": """" }}
If the photo is not a vehicle document, return {{""error"":""not-document""}}.";

    private static readonly HashSet<string> Types = ["registration", "inspection", "insurance", "service", "other"];

    /// <summary>The model's reply as a scan. Throws <see cref="UserFacingException"/> when it isn't a vehicle document or isn't JSON.</summary>
    public static VehicleDocumentScan Parse(string? raw)
    {
        JsonElement r;
        try { r = JsonDocument.Parse(LlmJson.ExtractJsonOrEmptyObject(raw)).RootElement.Clone(); }
        catch (JsonException) { throw new UserFacingException("Couldn't read that document. Try a clearer photo."); }
        if (r.ValueKind != JsonValueKind.Object) throw new UserFacingException("Couldn't read that document. Try a clearer photo.");
        if (HomeInput.JsonString(r, "error") is not null) throw new UserFacingException("That doesn't look like a vehicle document. Try another photo.");

        var type = HomeInput.JsonString(r, "documentType")?.ToLowerInvariant();
        var year = HomeInput.JsonNumber(r, "year") is { } y && y is >= 1900 and <= 2100 ? (int)y : (int?)null;
        var odo = HomeInput.JsonNumber(r, "odometer") is { } o && o is >= 0 and <= 10_000_000 ? (int)Math.Round(o) : (int?)null;
        return new VehicleDocumentScan(
            type != null && Types.Contains(type) ? type : "other",
            HomeInput.JsonString(r, "plate", 20)?.ToUpperInvariant(),
            HomeInput.JsonString(r, "make", 60), HomeInput.JsonString(r, "model", 60), year,
            HomeInput.JsonString(r, "vin", 30)?.ToUpperInvariant(),
            HomeInput.JsonDate(r, "registrationExpiry"), HomeInput.JsonDate(r, "inspectionExpiry"), HomeInput.JsonDate(r, "insuranceRenewal"),
            HomeInput.JsonString(r, "insurer", 100),
            HomeInput.JsonDate(r, "serviceDate"), odo, HomeInput.JsonString(r, "workDone", 1000),
            HomeInput.JsonNumber(r, "cost"), HomeInput.Currency(HomeInput.JsonString(r, "currency", 8)), HomeInput.JsonString(r, "garage", 120));
    }
}
