using System.Text;
using DocumentFormat.OpenXml.Packaging;
using PDFtoImage;
using ContractExplainer.Api.Services;
using SkiaSharp;
using UglyToad.PdfPig;

namespace ContractExplainer.Api.Features;

/// <summary>
/// The text of an uploaded contract. PDFs keep their line breaks (clause
/// headings matter for chunking); a scanned PDF is read page by page through
/// the vision model, and the caller is told the text came from images.
/// </summary>
public sealed class ContractReader
{
    public const int MaxOcrPages = 15;
    public const int MaxChars = 400_000;

    private readonly AiClient _vision;
    private readonly ILogger<ContractReader> _logger;

    public ContractReader(AiClient vision, ILogger<ContractReader> logger)
    {
        _vision = vision;
        _logger = logger;
    }

    public sealed record ReadResult(string Text, bool FromImages, int PagesRead, int PagesSkipped);

    public async Task<ReadResult> ReadAsync(byte[] bytes, string fileName, CancellationToken ct)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext == ".docx") return new ReadResult(Cap(DocxText(bytes, fileName)), false, 0, 0);
        if (ext != ".pdf") throw new UserFacingException("Upload a PDF or a Word .docx file.");

        var (text, emptyPages) = PdfText(bytes, fileName);
        if (text.Trim().Length >= 200 || emptyPages.Count == 0) return new ReadResult(Cap(text), false, 0, 0);

        // A scan: read the pages through the vision model.
        if (!_vision.IsAvailable)
            throw new UserFacingException("This PDF is a scan (pictures of pages), so it needs AI to read it, and AI isn't set up. Add a provider in Atrium's AI settings, or upload a PDF with selectable text or a Word file.");
        var images = RenderPages(bytes, emptyPages.Take(MaxOcrPages).ToList());
        if (images.Count == 0) images = EmbeddedImages(bytes, emptyPages.Take(MaxOcrPages).ToList());
        if (images.Count == 0) throw new UserFacingException("No text or page images could be read from that PDF.");

        var sb = new StringBuilder(text);
        foreach (var (img, mime) in images)
        {
            var page = await _vision.VisionAsync(img, mime,
                "You transcribe scanned documents. Return ONLY the text on the page, exactly as written, in reading order, keeping line breaks and clause numbers. No commentary.",
                "Transcribe this page.", 4000, ct);
            sb.AppendLine(page.Trim()).AppendLine();
        }
        return new ReadResult(Cap(sb.ToString()), true, images.Count, Math.Max(0, emptyPages.Count - images.Count));
    }

    private static string Cap(string s) { s = s.Replace("\r\n", "\n").Replace('\r', '\n'); return s.Length > MaxChars ? s[..MaxChars] : s; }

    /// <summary>Text per page, lines rebuilt from word positions, and the pages that had none.</summary>
    private (string Text, List<int> EmptyPages) PdfText(byte[] bytes, string fileName)
    {
        var sb = new StringBuilder();
        var empty = new List<int>();
        try
        {
            using var doc = PdfDocument.Open(bytes);
            foreach (var page in doc.GetPages())
            {
                var words = page.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)).ToList();
                if (words.Sum(w => w.Text.Length) < 20) { empty.Add(page.Number - 1); continue; }
                double? lastBottom = null;
                var line = new StringBuilder();
                foreach (var w in words)
                {
                    var bottom = w.BoundingBox.Bottom;
                    var height = Math.Max(1, w.BoundingBox.Height);
                    if (lastBottom is { } lb && Math.Abs(lb - bottom) > height * 0.6)
                    {
                        sb.AppendLine(line.ToString().TrimEnd());
                        line.Clear();
                    }
                    line.Append(w.Text).Append(' ');
                    lastBottom = bottom;
                }
                sb.AppendLine(line.ToString().TrimEnd()).AppendLine();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read PDF {File}", fileName);
            throw new UserFacingException("That PDF couldn't be opened. Is it password-protected or damaged?");
        }
        return (sb.ToString(), empty);
    }

    /// <summary>Pages rendered as JPEGs with PDFium, which reads any scan a viewer can show.</summary>
    private List<(byte[] Bytes, string Mime)> RenderPages(byte[] bytes, List<int> pages)
    {
        var list = new List<(byte[], string)>();
        if (!(OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())) return list;
        foreach (var p in pages)
        {
            try
            {
                using var bitmap = Conversion.ToImage(bytes, page: p, options: new RenderOptions(Dpi: 150));
                using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 80);
                list.Add((data.ToArray(), "image/jpeg"));
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not render page {Page}", p + 1); }
        }
        return list;
    }

    /// <summary>One line per paragraph (the extractor's InnerText runs paragraphs together).</summary>
    private string DocxText(byte[] bytes, string fileName)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            using var doc = WordprocessingDocument.Open(stream, false);
            var paragraphs = doc.MainDocumentPart?.Document?.Body?.Descendants<DocumentFormat.OpenXml.Wordprocessing.Paragraph>()
                .Select(p => p.InnerText).ToList();
            if (paragraphs is { Count: > 0 }) return string.Join("\n", paragraphs).Trim();
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not read the Word file {File}", fileName); }
        throw new UserFacingException("That Word file couldn't be opened. Is it a .docx (not an older .doc)?");
    }

    /// <summary>Images embedded in the given pages (a fallback when PDFium can't render them).</summary>
    private List<(byte[] Bytes, string Mime)> EmbeddedImages(byte[] bytes, List<int> pages)
    {
        var list = new List<(byte[], string)>();
        try
        {
            using var doc = PdfDocument.Open(bytes);
            foreach (var p in pages)
                foreach (var img in doc.GetPage(p + 1).GetImages())
                    if (img.TryGetPng(out var png) && png?.Length > 0) list.Add((png, "image/png"));
        }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not read the PDF's images"); }
        return list;
    }
}
