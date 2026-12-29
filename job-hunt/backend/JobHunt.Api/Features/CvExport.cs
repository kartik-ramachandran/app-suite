using System.Net;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace JobHunt.Api.Features;

/// <summary>A titled document of headed sections: a tailored CV or a cover letter.</summary>
public sealed record ExportDocument(string Title, IReadOnlyList<(string Heading, string Body)> Sections);

/// <summary>Tailored CV and cover letter as DOCX (OpenXml) or as print HTML for the PDF converter.</summary>
public static class CvExport
{
    public static byte[] ToDocx(ExportDocument doc)
    {
        using var ms = new MemoryStream();
        using (var word = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = word.AddMainDocumentPart();
            var body = new Body();
            main.Document = new Document(body);
            body.Append(Para(doc.Title, bold: true, halfPoints: 32, after: 200));
            foreach (var (heading, text) in doc.Sections)
            {
                if (!string.IsNullOrWhiteSpace(heading))
                    body.Append(Para(heading, bold: true, halfPoints: 26, after: 80, before: 240));
                foreach (var line in Lines(text))
                    body.Append(line.Bullet ? Para("• " + line.Text, indent: 360) : Para(line.Text));
            }
            body.Append(new SectionProperties(new PageMargin { Top = 1080, Bottom = 1080, Left = 1080U, Right = 1080U }));
            main.Document.Save();
        }
        return ms.ToArray();
    }

    public static string ToHtml(ExportDocument doc)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>").Append(E(doc.Title)).Append("</title><style>")
          .Append("body{font-family:Georgia,'Times New Roman',serif;color:#1c1e21;margin:0;padding:36px 48px;font-size:11pt;line-height:1.45}")
          .Append("h1{font-size:20pt;margin:0 0 14px}h2{font-size:13pt;margin:18px 0 6px;border-bottom:1px solid #ccc;padding-bottom:3px}")
          .Append("p{margin:0 0 6px}ul{margin:0 0 6px;padding-left:20px}li{margin:0 0 3px}")
          .Append("</style></head><body><h1>").Append(E(doc.Title)).Append("</h1>");
        foreach (var (heading, text) in doc.Sections)
        {
            if (!string.IsNullOrWhiteSpace(heading)) sb.Append("<h2>").Append(E(heading)).Append("</h2>");
            var inList = false;
            foreach (var line in Lines(text))
            {
                if (line.Bullet && !inList) { sb.Append("<ul>"); inList = true; }
                if (!line.Bullet && inList) { sb.Append("</ul>"); inList = false; }
                sb.Append(line.Bullet ? "<li>" : "<p>").Append(E(line.Text)).Append(line.Bullet ? "</li>" : "</p>");
            }
            if (inList) sb.Append("</ul>");
        }
        return sb.Append("</body></html>").ToString();
    }

    private static IEnumerable<(string Text, bool Bullet)> Lines(string text)
    {
        foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal) || line.StartsWith("• ", StringComparison.Ordinal))
                yield return (line[2..].Trim(), true);
            else
                yield return (line, false);
        }
    }

    private static Paragraph Para(string text, bool bold = false, int halfPoints = 22, int after = 60, int before = 0, int indent = 0)
    {
        var runProps = new RunProperties(new FontSize { Val = halfPoints.ToString() });
        if (bold) runProps.PrependChild(new Bold());
        var props = new ParagraphProperties(new SpacingBetweenLines { After = after.ToString(), Before = before.ToString() });
        if (indent > 0) props.Append(new Indentation { Left = indent.ToString() });
        return new Paragraph(props, new Run(runProps, new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
    }
}
