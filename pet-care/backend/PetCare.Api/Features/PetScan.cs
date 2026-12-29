using System.Text.Json;
using PetCare.Api.Services;

namespace PetCare.Api.Features;

public sealed record ScannedTreatment(string Name, string Kind, string? DateGiven, string? NextDue);

/// <summary>What a photographed vet record says. A suggestion the user confirms; never saved as is.</summary>
public sealed record VetRecordScan(string? VisitDate, string? Reason, string? Diagnosis, double? Cost, string? Currency, string? Clinic,
    string? Notes, IReadOnlyList<ScannedTreatment> Treatments);

internal static class PetScan
{
    public static string Prompt(string today) => $@"You transcribe a photo of a vet document: an invoice, visit summary, or vaccination certificate. Today is {today}.
Only copy what is written. Do not diagnose, interpret, or add advice. Leave out anything not shown. Return ONLY JSON (no fences):
{{ ""visitDate"": ""yyyy-MM-dd or empty"", ""reason"": ""reason for the visit as written"", ""diagnosis"": ""diagnosis as written, or empty"",
  ""cost"": null, ""currency"": ""ISO code like NZD"", ""clinic"": """", ""notes"": ""other written instructions, or empty"",
  ""treatments"": [ {{ ""name"": ""e.g. Rabies vaccine"", ""kind"": ""vaccine | flea | worming | other"", ""dateGiven"": ""yyyy-MM-dd"", ""nextDue"": ""yyyy-MM-dd or empty"" }} ] }}
If the photo is not a vet document, return {{""error"":""not-vet-record""}}.";

    private static readonly HashSet<string> Kinds = ["vaccine", "flea", "worming", "other"];

    public static VetRecordScan Parse(string? raw)
    {
        JsonElement r;
        try { r = JsonDocument.Parse(LlmJson.ExtractJsonOrEmptyObject(raw)).RootElement.Clone(); }
        catch (JsonException) { throw new UserFacingException("Couldn't read that record. Try a clearer photo."); }
        if (r.ValueKind != JsonValueKind.Object) throw new UserFacingException("Couldn't read that record. Try a clearer photo.");
        if (HomeInput.JsonString(r, "error") is not null) throw new UserFacingException("That doesn't look like a vet record. Try another photo.");

        var treatments = new List<ScannedTreatment>();
        if (r.TryGetProperty("treatments", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var t in arr.EnumerateArray().Take(20))
            {
                if (HomeInput.JsonString(t, "name", 120) is not { } name) continue;
                var kind = HomeInput.JsonString(t, "kind")?.ToLowerInvariant();
                treatments.Add(new ScannedTreatment(name, kind != null && Kinds.Contains(kind) ? kind : "other",
                    HomeInput.JsonDate(t, "dateGiven"), HomeInput.JsonDate(t, "nextDue")));
            }

        return new VetRecordScan(HomeInput.JsonDate(r, "visitDate"), HomeInput.JsonString(r, "reason", 300), HomeInput.JsonString(r, "diagnosis", 1000),
            HomeInput.JsonNumber(r, "cost"), HomeInput.Currency(HomeInput.JsonString(r, "currency", 8)), HomeInput.JsonString(r, "clinic", 120),
            HomeInput.JsonString(r, "notes", 2000), treatments);
    }
}
