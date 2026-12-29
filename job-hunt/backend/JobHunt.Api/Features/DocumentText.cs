using System.Text;
using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig;

namespace JobHunt.Api.Features;

/// <summary>Text out of an uploaded PDF or Word file. Unreadable files are logged and give "".</summary>
public sealed class DocumentText
{
    private readonly ILogger<DocumentText> _logger;
    public DocumentText(ILogger<DocumentText> logger) => _logger = logger;

    public string Pdf(byte[] bytes, string fileName)
    {
        var text = new StringBuilder();
        try
        {
            using var doc = PdfDocument.Open(bytes);
            foreach (var page in doc.GetPages())
            {
                var t = page.Text?.Trim() ?? "";
                if (t.Length > 0) text.AppendLine(t);
            }
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not read the PDF {File}", fileName); }
        return text.ToString();
    }

    /// <summary>One line per paragraph.</summary>
    public string Docx(byte[] bytes, string fileName)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            using var doc = WordprocessingDocument.Open(stream, false);
            var paragraphs = doc.MainDocumentPart?.Document?.Body?.Descendants<DocumentFormat.OpenXml.Wordprocessing.Paragraph>()
                .Select(p => p.InnerText).ToList();
            return paragraphs is { Count: > 0 } ? string.Join("\n", paragraphs).Trim() : "";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the Word file {File}", fileName);
            return "";
        }
    }
}
