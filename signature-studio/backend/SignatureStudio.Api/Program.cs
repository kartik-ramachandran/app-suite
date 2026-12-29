using SignatureStudio.Api.Middleware;
using System.Text.Json;
using System.Text.Json.Nodes;
using SignatureStudio.Api;

// Signature Studio: email signatures and business cards designed by AI from
// your details and a logo or photo. The AI proposes designs ten at a time; the
// ones you shortlist are saved on this computer.
//
//   POST   /api/signatures/generate   details -> { options: [{ id, name, style, html }] }
//   POST   /api/cards/generate        details -> { options: [{ id, name, style, front, back, size }] } (SVG)
//   GET    /api/shortlist             your saved signatures and cards
//   POST   /api/shortlist             save one
//   DELETE /api/shortlist/{id}        remove one
//   GET    /api/status                is an AI service set up?

var builder = WebApplication.CreateBuilder(args);

// appsettings.example.json (committed) supplies the defaults; appsettings.json
// (git-ignored, optional) and environment variables override it.
builder.Configuration.Sources.Insert(0, new Microsoft.Extensions.Configuration.Json.JsonConfigurationSource
{
    Path = "appsettings.example.json", Optional = true, ReloadOnChange = false,
});
builder.Services.AddSingleton<AiClient>();
builder.Services.AddSingleton<ShortlistStore>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 8 * 1024 * 1024);
var app = builder.Build();

// No sign-in here, so by default it only answers its own pages on this machine
// (Middleware/LocalMode.cs; LocalMode:Enabled defaults to true).
app.UseLocalModeGuard();
app.UseJsonExceptionHandler();
app.UseBaselineSecurityHeaders(app.Environment);

// A release build (launcher/scripts/build-apps.mjs) puts the built screens in
// wwwroot, so one process serves API + screens.
if (!app.Environment.IsDevelopment())
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.MapGet("/api/status", (AiClient ai) => new { aiReady = ai.IsConfigured });

app.MapPost("/api/signatures/generate", async (GenerateRequest req, AiClient ai, ILogger<Program> log, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Details?.FullName))
        return Results.BadRequest(new { error = "Add your name first." });
    var count = Math.Clamp(req.Count ?? 10, 1, 10);
    // Two smaller batches at once: quicker than one long answer, and each gets
    // its own set of layouts so the ten don't repeat each other.
    var half = (count + 1) / 2;
    var batches = new[] { (half, Layouts.Take(Layouts.Length / 2), 0), (count - half, Layouts.Skip(Layouts.Length / 2), 1) }
        .Where(b => b.Item1 > 0)
        .Select(b => GenerateBatch(ai, req, b.Item1, b.Item2.ToArray(), b.Item3, ct));
    var results = await Task.WhenAll(batches.Select(async t =>
    {
        try { return await t; }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "A batch of designs failed"); return (Options: new List<SignatureOption>(), Error: (ex as AiUnavailableException)?.Message); }
    }));
    var options = results.SelectMany(r => r.Options).ToList();
    if (options.Count == 0)
        return Results.Problem(results.Select(r => r.Error).FirstOrDefault(e => e is not null) ?? "No designs came back. Try again.", statusCode: 502);
    return Results.Ok(new { options });
});

app.MapPost("/api/cards/generate", async (CardRequest req, AiClient ai, ILogger<Program> log, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Details?.FullName))
        return Results.BadRequest(new { error = "Add your name first." });
    var count = Math.Clamp(req.Count ?? 10, 1, 10);
    var half = (count + 1) / 2;
    var (first, second) = BusinessCards.SplitLayouts();
    var batches = new[] { (half, first), (count - half, second) }
        .Where(b => b.Item1 > 0)
        .Select((b, i) => BusinessCards.GenerateBatch(ai, req, b.Item1, b.Item2, i, ct));
    var results = await Task.WhenAll(batches.Select(async t =>
    {
        try { return await t; }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "A batch of cards failed"); return (Options: new List<CardOption>(), Error: (ex as AiUnavailableException)?.Message); }
    }));
    var options = results.SelectMany(r => r.Options).ToList();
    if (options.Count == 0)
        return Results.Problem(results.Select(r => r.Error).FirstOrDefault(e => e is not null) ?? "No designs came back. Try again.", statusCode: 502);
    return Results.Ok(new { options });
});

app.MapGet("/api/shortlist", (ShortlistStore store) => store.All());
app.MapPost("/api/shortlist", (SavedSignature sig, ShortlistStore store) =>
{
    if (string.IsNullOrWhiteSpace(sig.Name)) return Results.BadRequest(new { error = "Give it a name first." });
    // The picture is placed inside the markup, so it may only be a real picture.
    sig = sig with { ImageDataUrl = AiClient.Picture.FromDataUrl(sig.ImageDataUrl)?.DataUrl };
    if (sig.Kind == "card")
    {
        var front = Markup.CleanSvg(sig.Html);
        if (front is null) return Results.BadRequest(new { error = "Nothing to save." });
        return Results.Ok(store.Add(sig with { Html = front, Back = Markup.CleanSvg(sig.Back), Size = sig.Size == "eu" ? "eu" : "us" }));
    }
    if (string.IsNullOrWhiteSpace(sig.Html)) return Results.BadRequest(new { error = "Nothing to save." });
    return Results.Ok(store.Add(sig with { Kind = "signature", Html = Markup.CleanHtml(sig.Html), Back = null }));
});
app.MapDelete("/api/shortlist/{id}", (string id, ShortlistStore store) => store.Remove(id) ? Results.NoContent() : Results.NotFound());

if (!app.Environment.IsDevelopment())
    app.MapFallbackToFile("index.html");

app.Run();

static async Task<(List<SignatureOption> Options, string? Error)> GenerateBatch(AiClient ai, GenerateRequest req, int count, string[] layouts, int batch, CancellationToken ct)
{
    var facts = BusinessCards.FactsOf(req.Details!);

    var image = req.ImageKind switch
    {
        "logo" => "There is a company LOGO. Use it once as <img src=\"{{IMAGE}}\" alt=\"Company logo\" width=\"...\" style=\"display:block;border:0;\"> with a sensible width between 80 and 160.",
        "photo" => "There is a head-and-shoulders PHOTO of the person. Use it once as <img src=\"{{IMAGE}}\" alt=\"Photo of the person\" width=\"...\" height=\"...\" style=\"display:block;border:0;border-radius:50%;\"> between 64 and 96 px square (round or rounded).",
        _ => "There is no image: design text-only signatures.",
    };
    var palette = req.Palette is { Length: > 0 } ? $"Brand colours taken from the image: {string.Join(", ", req.Palette.Take(4))}. Build each design around them (accents, name, divider), keeping text readable on white." : "No brand colours given: pick tasteful, professional colours.";
    var avoid = req.Avoid is { Length: > 0 } ? $"These designs already exist — make every new one clearly different from them: {string.Join("; ", req.Avoid.Take(40))}." : "";
    var reference = AiClient.Picture.FromDataUrl(req.Reference);

    var system = """
        You design email signatures that paste cleanly into Gmail, Outlook and Apple Mail.
        Reply with ONLY a JSON object: {"options":[{"name":"...","style":"...","html":"..."}]} — no prose, no code fences.
        Rules for every "html":
        - One <table> (tables for layout, nested tables allowed), max width 600px, cellpadding/cellspacing 0.
        - Inline style attributes only. No <style>, <script>, <link>, classes, ids, CSS variables, flexbox or grid.
        - Web-safe fonts only (Arial, Helvetica, Verdana, Tahoma, Trebuchet MS, Georgia, Times New Roman), 11–16px text.
        - Links: mailto: for email, tel: for phones, https:// for websites and social profiles. Social profiles as short text links (e.g. "LinkedIn"), never icon images.
        - Use ONLY the facts given. Never invent a phone number, address, link or title. Leave out anything not given.
        - The only image allowed is the one described; refer to it as src="{{IMAGE}}".
        - "name" is a 2–4 word name for the design (e.g. "Teal accent bar"); "style" is one short sentence on how it looks.
        """;
    var user = $"""
        Design {count} different email signatures for this person:
        {facts.ToJsonString(new JsonSerializerOptions { WriteIndented = true })}

        {image}
        {palette}
        Overall feel they asked for: {(string.IsNullOrWhiteSpace(req.Feel) ? "professional and modern" : req.Feel)}.
        {(reference is null ? $"Use a different layout for each, drawing on these: {string.Join("; ", layouts)}." : Reference.Instructions("email signature", batch))}
        {avoid}
        """;

    var text = await ai.CompleteAsync(system, user, ct, reference);
    var list = new List<SignatureOption>();
    var start = text.IndexOf('{');
    var end = text.LastIndexOf('}');
    if (start < 0 || end <= start) return (list, "The AI's answer wasn't in the expected shape.");
    JsonNode? root;
    try { root = JsonNode.Parse(text[start..(end + 1)]); } catch (JsonException) { return (list, "The AI's answer wasn't in the expected shape."); }
    foreach (var o in root?["options"]?.AsArray() ?? [])
    {
        var html = o?["html"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(html)) continue;
        list.Add(new SignatureOption(Guid.NewGuid().ToString("n")[..12], o?["name"]?.GetValue<string>() ?? "Signature", o?["style"]?.GetValue<string>() ?? "", Markup.CleanHtml(html)));
    }
    return (list, list.Count == 0 ? "No designs came back." : null);
}

public partial class Program
{
    /// <summary>Layout ideas handed out across the two batches, so the ten differ.</summary>
    internal static readonly string[] Layouts =
    [
        "image on the left, details on the right, thin vertical divider",
        "name large on top, small details row below, coloured accent bar",
        "minimal text-only, name bold, everything in one or two lines",
        "centred, stacked, image above the name",
        "compact card with a light border and rounded corners",
        "two columns: contact details left, company and links right",
        "bold coloured band behind the name and title",
        "elegant serif name with a fine horizontal rule",
        "image on the right, details on the left, coloured links",
        "tagline or quote under the details in italics, social links row",
    ];
}

public record SignatureDetails(
    string? FullName, string? JobTitle, string? Company, string? Department, string? Email, string? Phone, string? Mobile,
    string? Website, string? Address, string? Tagline, string? Pronouns, string? LinkedIn, string? Twitter, string? Instagram,
    string? GitHub, string? CalendarLink, string? Disclaimer);

public record GenerateRequest(SignatureDetails? Details, string? ImageKind, string[]? Palette, string? Feel, string[]? Avoid, int? Count, string? Reference = null);

public record SignatureOption(string Id, string Name, string Style, string Html);
