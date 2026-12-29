using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using A = DocumentFormat.OpenXml.Drawing;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Wordprocessing;
using Markdig;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SkiaSharp;

namespace PdfAI.API.Services;

public class DocumentConversionService
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<DocumentConversionService> _logger;
    private readonly PdfToolRunner _tools;
    private readonly PdfLayoutService _layoutService;

    public DocumentConversionService(
        IConfiguration configuration,
        ILogger<DocumentConversionService> logger,
        PdfToolRunner tools,
        PdfLayoutService layoutService)
    {
        _configuration = configuration;
        _logger = logger;
        _tools = tools;
        _layoutService = layoutService;
    }

    public async Task<byte[]> ConvertPdfToWord(byte[] pdfBytes, CancellationToken cancellationToken = default)
    {
        return EditableDocumentWriter.WriteWord(await _layoutService.ExtractAsync(pdfBytes, ExtractOptions.ForOffice(), cancellationToken));
    }

    public async Task<byte[]> ConvertPdfToExcel(byte[] pdfBytes, CancellationToken cancellationToken = default)
    {
        return EditableDocumentWriter.WriteExcel(await _layoutService.ExtractAsync(pdfBytes, ExtractOptions.ForOffice(), cancellationToken));
    }

    public async Task<byte[]> ConvertPdfToPowerPoint(byte[] pdfBytes, CancellationToken cancellationToken = default)
    {
        return EditableDocumentWriter.WritePowerPoint(await _layoutService.ExtractAsync(pdfBytes, ExtractOptions.ForOffice(), cancellationToken));
    }

    public Task<List<byte[]>> ConvertPdfToImages(byte[] pdfBytes, string format, int dpi = 220, CancellationToken cancellationToken = default)
    {
        return _tools.RenderPagesAsync(pdfBytes, format, dpi, cancellationToken);
    }

    public Task<List<byte[]>> RenderPdfPreviewImages(byte[] pdfBytes)
    {
        return _tools.RenderPagesAsync(pdfBytes, "jpg", 72);
    }

    public byte[] ConvertPdfToHtml(byte[] pdfBytes)
    {
        var pageImages = _tools.RenderPagesAsync(pdfBytes, "png", 220).GetAwaiter().GetResult();
        var html = new StringBuilder();
        html.AppendLine("<!doctype html><html><head><meta charset=\"utf-8\"><title>Converted PDF</title><style>");
        html.AppendLine("body{margin:0;background:#e5e7eb;color:#111827;font-family:Arial,sans-serif}.page{display:block;width:min(100%,var(--page-width));margin:24px auto;background:white;box-shadow:0 10px 30px rgba(15,23,42,.18)}img{display:block;width:100%;height:auto}");
        html.AppendLine("@media print{body{background:white}.page{margin:0 auto;box-shadow:none;break-after:page}.page:last-child{break-after:auto}}");
        html.AppendLine("</style></head><body>");

        for (var index = 0; index < pageImages.Count; index++)
        {
            var imageSize = GetImageSize(pageImages[index]);
            var data = Convert.ToBase64String(pageImages[index]);
            html.AppendLine($"<main class=\"page\" style=\"--page-width:{imageSize.Width}px\" aria-label=\"Page {index + 1}\"><img src=\"data:image/png;base64,{data}\" width=\"{imageSize.Width}\" height=\"{imageSize.Height}\" alt=\"Page {index + 1}\"></main>");
        }

        html.AppendLine("</body></html>");
        return Encoding.UTF8.GetBytes(html.ToString());
    }

    public byte[] ConvertPdfToMarkdown(byte[] pdfBytes)
    {
        var pageImages = _tools.RenderPagesAsync(pdfBytes, "png", 180).GetAwaiter().GetResult();
        var markdown = new StringBuilder();
        markdown.AppendLine("# Converted PDF");
        markdown.AppendLine();
        markdown.AppendLine("> This Markdown preserves the original PDF styling by embedding each rendered page as an image.");
        markdown.AppendLine();

        for (var index = 0; index < pageImages.Count; index++)
        {
            var data = Convert.ToBase64String(pageImages[index]);
            markdown.AppendLine($"## Page {index + 1}");
            markdown.AppendLine();
            markdown.AppendLine($"![Page {index + 1}](data:image/png;base64,{data})");
            markdown.AppendLine();
        }

        return Encoding.UTF8.GetBytes(markdown.ToString());
    }

    public async Task<byte[]> ConvertPdfToText(byte[] pdfBytes, CancellationToken cancellationToken = default)
    {
        var configuredPath = _configuration["Tools:Poppler:PdfToTextPath"];
        var executable = string.IsNullOrWhiteSpace(configuredPath) ? GetSiblingToolPath("pdftotext") : configuredPath;
        var tempDirectory = Directory.CreateTempSubdirectory("pdfsuite-text-");
        var inputPath = Path.Combine(tempDirectory.FullName, "input.pdf");
        var outputPath = Path.Combine(tempDirectory.FullName, "converted.txt");

        try
        {
            await File.WriteAllBytesAsync(inputPath, pdfBytes, cancellationToken);
            await RunTool(executable, ["-layout", "-enc", "UTF-8", inputPath, outputPath], cancellationToken);
            return await File.ReadAllBytesAsync(outputPath, cancellationToken);
        }
        finally
        {
            tempDirectory.Delete(true);
        }
    }

    public Task<byte[]> ConvertWordToPdf(byte[] docxBytes, string extension = ".docx", CancellationToken cancellationToken = default)
    {
        return ConvertOfficeToPdfAsync(docxBytes, NormalizeOfficeExtension(extension, ".docx", ".doc"), ExportWordToPdf, cancellationToken);
    }

    public Task<byte[]> ConvertExcelToPdf(byte[] xlsxBytes, string extension = ".xlsx", CancellationToken cancellationToken = default)
    {
        return ConvertOfficeToPdfAsync(xlsxBytes, NormalizeOfficeExtension(extension, ".xlsx", ".xls"), ExportExcelToPdf, cancellationToken);
    }

    public Task<byte[]> ConvertPowerPointToPdf(byte[] pptxBytes, string extension = ".pptx", CancellationToken cancellationToken = default)
    {
        return ConvertOfficeToPdfAsync(pptxBytes, NormalizeOfficeExtension(extension, ".pptx", ".ppt"), ExportPowerPointToPdf, cancellationToken);
    }

    /// <summary>
    /// Renders user-supplied HTML to PDF in headless Chromium.
    ///
    /// The HTML is untrusted, and a browser pointed at it from a file:// origin
    /// will happily embed file:///etc/passwd in an iframe, or fetch
    /// http://169.254.169.254/ — and print the result into the PDF it hands
    /// back. Four independent layers stop that; any one of them alone closes the
    /// obvious attacks, together they leave nothing to chain:
    ///   1. Sanitise (<see cref="SanitizeHtmlForRender"/>): script, iframe,
    ///      object, embed, link, meta, base, form controls are dropped, and every
    ///      URL — src, href, srcset, CSS url() — must be a data:image/… URI.
    ///      Relative URLs are dropped too, because relative to a file:// page they
    ///      are file reads.
    ///   2. A Content-Security-Policy meta tag (default-src 'none'; images, fonts
    ///      and styles only from data:/inline) so the engine itself refuses any
    ///      load the sanitiser might have missed, file: included.
    ///   3. Chromium settings: JavaScript blocked in a throwaway profile, no
    ///      network (all hosts resolve to NOTFOUND and every request goes to a
    ///      dead proxy, loopback included), and --allow-file-access-from-files
    ///      never set. JavaScript is blocked with the browser's own site setting,
    ///      not --blink-settings=scriptEnabled=false: current Chrome and Edge run
    ///      --print-to-pdf from an internal scripted page, so that flag makes them
    ///      exit without writing a PDF.
    ///   4. The page lives alone in a fresh temp directory, so even a relative
    ///      path that slipped through has nothing next to it to read.
    /// --no-sandbox is only passed when the process runs as root (typical in a
    /// container), where Chromium refuses to start otherwise; layers 1–4 are
    /// what keep that case safe.
    /// </summary>
    public async Task<byte[]> ConvertHtmlToPdf(byte[] htmlBytes, CancellationToken cancellationToken = default)
    {
        var browser = GetBrowserPath();
        var tempDirectory = Directory.CreateTempSubdirectory("pdfsuite-htmltopdf-");
        var pageDirectory = Directory.CreateDirectory(Path.Combine(tempDirectory.FullName, "page"));
        var profileDirectory = Directory.CreateDirectory(Path.Combine(tempDirectory.FullName, "profile"));
        var inputPath = Path.Combine(pageDirectory.FullName, "input.html");
        var outputPath = Path.Combine(tempDirectory.FullName, "converted.pdf");

        try
        {
            var safeHtml = SanitizeHtmlForRender(Encoding.UTF8.GetString(htmlBytes));
            await File.WriteAllTextAsync(inputPath, safeHtml, new UTF8Encoding(false), cancellationToken);
            var settings = profileDirectory.CreateSubdirectory("Default");
            await File.WriteAllTextAsync(Path.Combine(settings.FullName, "Preferences"),
                """{"profile":{"default_content_setting_values":{"javascript":2}}}""", cancellationToken);

            var args = new List<string>
            {
                "--headless",
                "--disable-gpu",
                "--disable-dev-shm-usage",
                "--disable-extensions",
                "--disable-background-networking",
                "--disable-sync",
                "--no-first-run",
                "--no-default-browser-check",
                // With a fresh profile, Chrome otherwise waits on first-run work and never exits.
                "--incognito",
                "--host-resolver-rules=MAP * ~NOTFOUND",
                "--proxy-server=http://127.0.0.1:9",
                "--proxy-bypass-list=<-loopback>",
                $"--user-data-dir={profileDirectory.FullName}",
                // Suppresses Chromium's default print header/footer (date, and the
                // source file:// URL + page number), which would otherwise leak
                // the temp input path into the generated PDF.
                "--print-to-pdf-no-header",
                "--no-pdf-header-footer",
                $"--print-to-pdf={outputPath}",
            };
            if (RunningAsRoot()) args.Insert(0, "--no-sandbox");
            args.Add(new Uri(inputPath).AbsoluteUri);

            await RunTool(browser, args, cancellationToken, TimeSpan.FromSeconds(90));
            if (!File.Exists(outputPath))
            {
                throw new InvalidOperationException("Browser PDF export did not produce an output file.");
            }

            return await File.ReadAllBytesAsync(outputPath, cancellationToken);
        }
        finally
        {
            try { tempDirectory.Delete(true); } catch { /* Chromium may still hold the profile briefly */ }
        }
    }

    private const string RenderCsp =
        "default-src 'none'; img-src data:; font-src data:; style-src 'unsafe-inline' data:; " +
        "media-src 'none'; frame-src 'none'; child-src 'none'; object-src 'none'; script-src 'none'; " +
        "connect-src 'none'; form-action 'none'; base-uri 'none'";

    /// <summary>
    /// Strips everything from untrusted HTML that could make the renderer load a
    /// resource, then pins the result with a CSP and UTF-8 charset. Public for tests.
    /// </summary>
    public static string SanitizeHtmlForRender(string html)
    {
        var sanitizer = new Ganss.Xss.HtmlSanitizer();
        foreach (var tag in new[] { "style", "html", "head", "body", "title", "main", "section", "article",
                                    "header", "footer", "nav", "aside", "figure", "figcaption", "mark", "picture" })
            sanitizer.AllowedTags.Add(tag);
        foreach (var tag in new[] { "script", "iframe", "frame", "frameset", "object", "embed", "applet", "link",
                                    "meta", "base", "form", "input", "button", "textarea", "select", "portal",
                                    "audio", "video", "source", "track", "svg", "math" })
            sanitizer.AllowedTags.Remove(tag);
        sanitizer.AllowedAttributes.Add("class");
        sanitizer.AllowedAttributes.Add("id");
        sanitizer.AllowedSchemes.Clear();
        sanitizer.AllowedSchemes.Add("data");
        sanitizer.FilterUrl += (_, e) =>
        {
            var url = (e.SanitizedUrl ?? e.OriginalUrl ?? string.Empty).Trim();
            e.SanitizedUrl = url.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)
                             || url.StartsWith("data:font/", StringComparison.OrdinalIgnoreCase)
                             || url.StartsWith("data:application/font", StringComparison.OrdinalIgnoreCase)
                ? url
                : null;
        };

        var clean = sanitizer.SanitizeDocument(html ?? string.Empty);
        var pin = $"<meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\"{RenderCsp}\">";
        var headIndex = clean.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
        return headIndex >= 0
            ? clean.Insert(headIndex + "<head>".Length, pin)
            : $"<!doctype html><html><head>{pin}</head><body>{clean}</body></html>";
    }

    private static bool RunningAsRoot()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return false;
        try { return geteuid() == 0; }
        catch { return string.Equals(Environment.UserName, "root", StringComparison.Ordinal); }
    }

    [DllImport("libc", SetLastError = false)]
    private static extern uint geteuid();

    // Raw HTML inside the Markdown goes through the same sanitiser.
    public Task<byte[]> ConvertMarkdownToPdf(byte[] markdownBytes, CancellationToken cancellationToken = default)
    {
        var html = MarkdownToHtml(Encoding.UTF8.GetString(markdownBytes));
        return ConvertHtmlToPdf(Encoding.UTF8.GetBytes(html), cancellationToken);
    }

    private static string MarkdownToHtml(string markdown)
    {
        var pipeline = new MarkdownPipelineBuilder()
            .UseAdvancedExtensions()
            .UseSoftlineBreakAsHardlineBreak()
            .Build();

        var html = new StringBuilder();
        html.AppendLine("<!doctype html><html><head><meta charset=\"utf-8\"><style>");
        html.AppendLine("@page{margin:28mm 22mm}*{box-sizing:border-box}body{max-width:920px;margin:0 auto;color:#111827;font-family:Arial,Helvetica,sans-serif;font-size:14px;line-height:1.55;overflow-wrap:break-word}");
        html.AppendLine("h1,h2,h3,h4,h5,h6{color:#0f172a;line-height:1.2;margin:1.3em 0 .55em;font-weight:700;white-space:normal}h1{font-size:32px;border-bottom:1px solid #e2e8f0;padding-bottom:10px}h2{font-size:24px;border-bottom:1px solid #e2e8f0;padding-bottom:8px}h3{font-size:19px}p{margin:.75em 0;white-space:pre-wrap}");
        html.AppendLine("a{color:#2563eb;text-decoration:underline}strong{font-weight:700}em{font-style:italic}hr{border:0;border-top:1px solid #e2e8f0;margin:24px 0}ul,ol{padding-left:28px;margin:.75em 0}li{margin:.25em 0}li>p{margin:.35em 0}");
        html.AppendLine("blockquote{border-left:4px solid #cbd5e1;margin:16px 0;padding:2px 0 2px 16px;color:#475569;background:#f8fafc;white-space:pre-wrap}code,pre{font-family:Consolas,'Liberation Mono',Menlo,monospace;background:#f1f5f9;border-radius:6px}code{padding:2px 5px;font-size:.92em}pre{padding:14px;overflow-wrap:anywhere;white-space:pre-wrap;page-break-inside:avoid}pre code{padding:0;background:transparent}");
        html.AppendLine("table{width:100%;border-collapse:collapse;margin:18px 0;page-break-inside:auto;white-space:normal}thead{display:table-header-group}tr{page-break-inside:avoid;page-break-after:auto}th,td{border:1px solid #cbd5e1;padding:8px 10px;vertical-align:top;text-align:left}th{background:#f1f5f9;color:#0f172a;font-weight:700}tbody tr:nth-child(even){background:#f8fafc}");
        html.AppendLine("img{max-width:100%;height:auto}input[type=checkbox]{margin-right:6px}.contains-task-list{list-style:none;padding-left:8px}");
        html.AppendLine("</style></head><body>");
        html.AppendLine(Markdown.ToHtml(markdown, pipeline));
        html.AppendLine("</body></html>");
        return html.ToString();
    }

    public byte[] ConvertTextToPdf(byte[] textBytes)
    {
        var text = Encoding.UTF8.GetString(textBytes);
        return CreateTextPdf(text);
    }

    public byte[] ConvertImagesToPdf(IReadOnlyList<byte[]> imageBytes)
    {
        if (imageBytes.Count == 0)
        {
            throw new ArgumentException("At least one image is required.", nameof(imageBytes));
        }

        using var document = new PdfDocument();
        foreach (var bytes in imageBytes)
        {
            if (bytes.Length == 0)
            {
                throw new ArgumentException("One of the selected images is empty.");
            }

            using var stream = new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: true);
            using var image = XImage.FromStream(stream) ?? throw new InvalidOperationException("One of the selected images could not be opened. Please use a valid JPG or PNG file.");
            var page = document.AddPage();
            page.Width = XUnit.FromPoint(image.PointWidth);
            page.Height = XUnit.FromPoint(image.PointHeight);

            using var graphics = XGraphics.FromPdfPage(page);
            graphics.DrawImage(image, 0, 0, page.Width.Point, page.Height.Point);
        }

        using var output = new MemoryStream();
        document.Save(output);
        return output.ToArray();
    }

    private static IEnumerable<string> SplitLines(string text)
    {
        return text.Replace("\r\n", "\n").Split('\n');
    }

    private static string ExtractWordText(byte[] docxBytes)
    {
        using var stream = new MemoryStream(docxBytes);
        using var document = WordprocessingDocument.Open(stream, false);
        return document.MainDocumentPart?.Document?.Body?.InnerText?.Trim() ?? string.Empty;
    }

    private static string ExtractExcelText(byte[] xlsxBytes)
    {
        using var stream = new MemoryStream(xlsxBytes);
        using var document = SpreadsheetDocument.Open(stream, false);
        var workbookPart = document.WorkbookPart;
        var output = new StringBuilder();

        if (workbookPart?.Workbook?.Sheets is not Sheets sheets)
            return string.Empty;

        var sharedStrings = workbookPart.SharedStringTablePart?.SharedStringTable;

        foreach (var sheet in sheets.Elements<Sheet>())
        {
            var sheetRelationshipId = sheet.Id?.Value;
            if (string.IsNullOrWhiteSpace(sheetRelationshipId)) continue;

            var worksheetPart = (WorksheetPart?)workbookPart.GetPartById(sheetRelationshipId);
            if (worksheetPart?.Worksheet is null) continue;

            output.AppendLine(sheet.Name?.Value ?? "Sheet");
            foreach (var row in worksheetPart.Worksheet.Descendants<Row>())
            {
                var values = row.Elements<Cell>()
                    .Select(cell => GetCellText(cell, sharedStrings))
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .ToArray();

                if (values.Length > 0)
                    output.AppendLine(string.Join("    ", values));
            }
            output.AppendLine();
        }

        return output.ToString().Trim();
    }

    private static string GetCellText(Cell cell, SharedStringTable? sharedStrings)
    {
        var rawValue = cell.CellValue?.Text ?? cell.InnerText ?? string.Empty;
        if (cell.DataType?.Value == CellValues.SharedString && int.TryParse(rawValue, out var sharedStringIndex))
            return sharedStrings?.Elements<SharedStringItem>().ElementAtOrDefault(sharedStringIndex)?.InnerText ?? string.Empty;

        return rawValue;
    }

    private static string ExtractPowerPointText(byte[] pptxBytes)
    {
        using var stream = new MemoryStream(pptxBytes);
        using var document = PresentationDocument.Open(stream, false);
        var output = new StringBuilder();
        var slideNumber = 1;

        foreach (var slidePart in document.PresentationPart?.SlideParts ?? Enumerable.Empty<SlidePart>())
        {
            if (slidePart.Slide is null) continue;

            var lines = slidePart.Slide.Descendants<A.Text>()
                .Select(t => t.Text)
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .ToArray();

            output.AppendLine($"Slide {slideNumber}");
            foreach (var line in lines) output.AppendLine(line);
            output.AppendLine();
            slideNumber++;
        }

        return output.ToString().Trim();
    }

    private async Task<byte[]> ConvertOfficeToPdfAsync(byte[] inputBytes, string extension, Action<string, string> export, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return ConvertViaCom(inputBytes, extension, export);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("not installed", StringComparison.OrdinalIgnoreCase))
            {
                // Office not installed — fall through to LibreOffice
            }
        }

        try
        {
            return await ConvertViaLibreOffice(inputBytes, extension, cancellationToken);
        }
        catch (Exception libreEx) when (!OperatingSystem.IsWindows() && libreEx is not OperationCanceledException)
        {
            _logger.LogWarning(libreEx, "LibreOffice conversion failed for {Extension}; falling back to text extraction", extension);

            var text = extension switch
            {
                ".docx" or ".doc" => ExtractWordText(inputBytes),
                ".xlsx" or ".xls" => ExtractExcelText(inputBytes),
                ".pptx" or ".ppt" => ExtractPowerPointText(inputBytes),
                _ => string.Empty
            };

            if (string.IsNullOrWhiteSpace(text))
                throw new UserFacingException(
                    "LibreOffice couldn't convert this file and no text could be read from it. " +
                    "It may be image-only, password-protected, or corrupted.", libreEx);

            return CreateTextPdf(text);
        }
    }

    private static byte[] ConvertViaCom(byte[] inputBytes, string extension, Action<string, string> export)
    {
        var tempDirectory = Directory.CreateTempSubdirectory("pdfsuite-office-");
        var inputPath = Path.Combine(tempDirectory.FullName, $"input{extension}");
        var outputPath = Path.Combine(tempDirectory.FullName, "converted.pdf");

        try
        {
            File.WriteAllBytes(inputPath, inputBytes);
            export(inputPath, outputPath);
            if (!File.Exists(outputPath))
                throw new InvalidOperationException("Office PDF export did not produce an output file.");

            return File.ReadAllBytes(outputPath);
        }
        finally
        {
            try { tempDirectory.Delete(true); } catch { }
        }
    }

    private async Task<byte[]> ConvertViaLibreOffice(byte[] inputBytes, string extension, CancellationToken cancellationToken)
    {
        var soffice = FindLibreOffice();
        var tempDirectory = Directory.CreateTempSubdirectory("pdfsuite-libre-");
        var inputPath = Path.Combine(tempDirectory.FullName, $"input{extension}");
        // Isolated HOME per request so LibreOffice creates a fresh profile and cannot
        // conflict with concurrent or previously crashed conversions.
        var homeDir = Path.Combine(tempDirectory.FullName, "home");
        Directory.CreateDirectory(homeDir);

        try
        {
            await File.WriteAllBytesAsync(inputPath, inputBytes, cancellationToken);

            // A fresh profile per run, pre-seeded so that a document cannot make
            // LibreOffice reach out: linked images/OLE objects and any other
            // HTTP(S)/FTP fetch go to a dead manual proxy, macros are disabled
            // outright, and untrusted referer links are blocked.
            var profileDir = Path.Combine(tempDirectory.FullName, "profile");
            WriteLockedDownLibreOfficeProfile(profileDir);

            // ArgumentList (not an Arguments string) so paths reach execv()
            // verbatim. xvfb-run provides a minimal virtual X11 display so
            // LibreOffice's X11 init succeeds even in headless containers.
            var xvfbRun = "/usr/bin/xvfb-run";
            var useXvfb = File.Exists(xvfbRun);
            var args = new List<string>();
            if (useXvfb)
            {
                args.Add("--auto-servernum");
                args.Add("--server-args=-screen 0 1x1x8");
                args.Add(soffice);
            }
            args.AddRange(new[]
            {
                $"-env:UserInstallation={new Uri(profileDir + Path.DirectorySeparatorChar).AbsoluteUri}",
                "--headless", "--norestore", "--nolockcheck", "--nodefault", "--nologo",
                "--convert-to", "pdf", "--outdir", tempDirectory.FullName, inputPath,
            });

            var result = await ProcessRunner.RunAsync(
                useXvfb ? xvfbRun : soffice,
                args,
                TimeSpan.FromMinutes(3),
                cancellationToken,
                environment: new Dictionary<string, string?>
                {
                    ["HOME"] = homeDir,
                    ["DBUS_SESSION_BUS_ADDRESS"] = "/dev/null",
                    ["http_proxy"] = "http://127.0.0.1:9",
                    ["https_proxy"] = "http://127.0.0.1:9",
                    ["no_proxy"] = "",
                });
            if (result.TimedOut)
                throw new TimeoutException("LibreOffice did not finish converting the document within 3 minutes.");

            var stdout = result.StdOut;
            var stderr = result.StdErr;

            _logger.LogInformation("LibreOffice exit={Code} stdout={Out} stderr={Err}",
                result.ExitCode, Truncate(stdout.Trim(), 500), Truncate(stderr.Trim(), 500));

            // LibreOffice names output after the input stem — look for "input.pdf"
            var outputPath = Path.Combine(tempDirectory.FullName, "input.pdf");
            if (!File.Exists(outputPath))
            {
                // Fall back: any PDF in the temp dir
                var anyPdf = Directory.GetFiles(tempDirectory.FullName, "*.pdf").FirstOrDefault();
                if (anyPdf != null) return File.ReadAllBytes(anyPdf);

                throw new InvalidOperationException(
                    $"LibreOffice (exit {result.ExitCode}) produced no output. " +
                    $"{Truncate((string.IsNullOrWhiteSpace(stderr) ? stdout : stderr).Trim(), 500)}");
            }

            return File.ReadAllBytes(outputPath);
        }
        finally
        {
            try { tempDirectory.Delete(true); } catch { }
        }
    }

    /// <summary>
    /// Seeds a brand-new LibreOffice user profile with settings that stop a
    /// converted document from fetching anything: manual proxy to a closed port
    /// for every scheme (no exceptions), macros off, untrusted links blocked.
    /// </summary>
    private static void WriteLockedDownLibreOfficeProfile(string profileDir)
    {
        var userDir = Path.Combine(profileDir, "user");
        Directory.CreateDirectory(userDir);
        static string Item(string path, string prop, string type, string value) =>
            $"<item oor:path=\"{path}\"><prop oor:name=\"{prop}\" oor:op=\"fuse\"><value>{value}</value></prop></item>";
        var xcu = new StringBuilder();
        xcu.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        xcu.AppendLine("<oor:items xmlns:oor=\"http://openoffice.org/2001/registry\" xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">");
        xcu.AppendLine(Item("/org.openoffice.Inet/Settings", "ooInetProxyType", "int", "1"));
        foreach (var scheme in new[] { "HTTP", "HTTPS", "FTP" })
        {
            xcu.AppendLine(Item("/org.openoffice.Inet/Settings", $"ooInet{scheme}ProxyName", "string", "127.0.0.1"));
            xcu.AppendLine(Item("/org.openoffice.Inet/Settings", $"ooInet{scheme}ProxyPort", "int", "9"));
        }
        xcu.AppendLine(Item("/org.openoffice.Inet/Settings", "ooInetNoProxy", "string", ""));
        xcu.AppendLine(Item("/org.openoffice.Office.Common/Security/Scripting", "MacroSecurityLevel", "int", "3"));
        xcu.AppendLine(Item("/org.openoffice.Office.Common/Security/Scripting", "DisableMacrosExecution", "boolean", "true"));
        xcu.AppendLine(Item("/org.openoffice.Office.Common/Security/Scripting", "BlockUntrustedRefererLinks", "boolean", "true"));
        xcu.AppendLine(Item("/org.openoffice.Office.Common/Misc", "UseLocking", "boolean", "false"));
        xcu.AppendLine("</oor:items>");
        File.WriteAllText(Path.Combine(userDir, "registrymodifications.xcu"), xcu.ToString(), new UTF8Encoding(false));
    }

    private string FindLibreOffice()
    {
        var configured = _configuration["Tools:LibreOffice:SofficePath"] ?? _configuration["Tools:LibreOffice:Path"];
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        var candidates = OperatingSystem.IsWindows()
            ? new[]
            {
                @"C:\Program Files\LibreOffice\program\soffice.exe",
                @"C:\Program Files (x86)\LibreOffice\program\soffice.exe"
            }
            : new[]
            {
                "/usr/bin/soffice",
                "/usr/local/bin/soffice",
                "/opt/libreoffice/program/soffice"
            };

        return candidates.FirstOrDefault(File.Exists)
            ?? throw new UserFacingException(
                "Neither Microsoft Office nor LibreOffice is available. " +
                "Install LibreOffice or set Tools:LibreOffice:SofficePath in appsettings.");
    }

    private static string NormalizeOfficeExtension(string extension, params string[] allowedExtensions)
    {
        var normalized = Path.GetExtension(extension);
        if (string.IsNullOrWhiteSpace(normalized))
            normalized = extension;

        normalized = normalized.StartsWith('.') ? normalized.ToLowerInvariant() : $".{normalized.ToLowerInvariant()}";
        return allowedExtensions.Contains(normalized) ? normalized : allowedExtensions[0];
    }

#pragma warning disable CA1416
    private static void ExportWordToPdf(string inputPath, string outputPath)
    {
        dynamic? app = null;
        dynamic? document = null;
        try
        {
            var wordType = Type.GetTypeFromProgID("Word.Application") ?? throw new InvalidOperationException("Microsoft Word is not installed.");
            app = Activator.CreateInstance(wordType) ?? throw new InvalidOperationException("Could not start Microsoft Word.");
            app.AutomationSecurity = 3; // msoAutomationSecurityForceDisable: never run macros in an uploaded file
            app.Visible = false;
            app.DisplayAlerts = 0;
            document = app.Documents.Open(inputPath, ReadOnly: true, Visible: false);
            document.ExportAsFixedFormat(outputPath, 17);
        }
        finally
        {
            if (document is not null)
            {
                try { document.Close(false); } catch { }
                Marshal.FinalReleaseComObject(document);
            }
            if (app is not null)
            {
                try { app.Quit(false); } catch { }
                Marshal.FinalReleaseComObject(app);
            }
        }
    }

    private static void ExportExcelToPdf(string inputPath, string outputPath)
    {
        dynamic? app = null;
        dynamic? workbook = null;
        try
        {
            var excelType = Type.GetTypeFromProgID("Excel.Application") ?? throw new InvalidOperationException("Microsoft Excel is not installed.");
            app = Activator.CreateInstance(excelType) ?? throw new InvalidOperationException("Could not start Microsoft Excel.");
            app.AutomationSecurity = 3; // msoAutomationSecurityForceDisable: never run macros in an uploaded file
            app.Visible = false;
            app.DisplayAlerts = false;
            workbook = app.Workbooks.Open(inputPath, ReadOnly: true);
            workbook.ExportAsFixedFormat(0, outputPath);
        }
        finally
        {
            if (workbook is not null)
            {
                try { workbook.Close(false); } catch { }
                Marshal.FinalReleaseComObject(workbook);
            }
            if (app is not null)
            {
                try { app.Quit(); } catch { }
                Marshal.FinalReleaseComObject(app);
            }
        }
    }

    private static void ExportPowerPointToPdf(string inputPath, string outputPath)
    {
        dynamic? app = null;
        dynamic? presentation = null;
        try
        {
            var powerPointType = Type.GetTypeFromProgID("PowerPoint.Application") ?? throw new InvalidOperationException("Microsoft PowerPoint is not installed.");
            app = Activator.CreateInstance(powerPointType) ?? throw new InvalidOperationException("Could not start Microsoft PowerPoint.");
            app.AutomationSecurity = 3; // msoAutomationSecurityForceDisable: never run macros in an uploaded file
            app.Visible = -1;

            // PowerPoint COM is sensitive to optional/named arguments — use positional order.
            presentation = app.Presentations.Open(inputPath, -1, 0, -1);
            presentation.SaveAs(outputPath, 32);
        }
        catch (COMException ex)
        {
            throw new UserFacingException("PowerPoint could not open this deck. Close any PowerPoint dialogs, make sure the file is a valid .pptx/.ppt file, and try again.", ex);
        }
        finally
        {
            if (presentation is not null)
            {
                try { presentation.Close(); } catch { }
                Marshal.FinalReleaseComObject(presentation);
            }
            if (app is not null)
            {
                try { app.Quit(); } catch { }
                Marshal.FinalReleaseComObject(app);
            }
        }
    }
#pragma warning restore CA1416

    private string GetBrowserPath()
    {
        var configured = _configuration["Tools:Browser:Path"];
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        var candidates = new[]
        {
            "/usr/bin/chromium",
            "/usr/bin/chromium-browser",
            "/usr/bin/google-chrome",
            "/usr/bin/microsoft-edge",
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
        };

        return candidates.FirstOrDefault(File.Exists) ?? (OperatingSystem.IsWindows() ? "msedge" : "chromium");
    }

    private string GetSiblingToolPath(string toolName)
    {
        var pdfToPpm = _configuration["Tools:Poppler:PdfToPpmPath"];
        if (!string.IsNullOrWhiteSpace(pdfToPpm))
        {
            var directory = Path.GetDirectoryName(pdfToPpm);
            var siblingPath = directory is null ? null : Path.Combine(directory, $"{toolName}.exe");
            if (!string.IsNullOrWhiteSpace(siblingPath) && File.Exists(siblingPath))
                return siblingPath;
        }

        return toolName;
    }

    private static (int Width, int Height) GetImageSize(byte[] imageBytes)
    {
        using var bitmap = SKBitmap.Decode(imageBytes);
        return bitmap is null ? (1200, 1600) : (bitmap.Width, bitmap.Height);
    }

    private static byte[] CreateTextPdf(string text)
    {
        using var document = new PdfDocument();
        var font = new XFont("Arial", 11);
        var page = document.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        var graphics = XGraphics.FromPdfPage(page);
        var margin = 42d;
        var y = margin;
        var lineHeight = 16d;
        var maxChars = 96;

        foreach (var rawLine in SplitLines(text))
        {
            foreach (var line in WrapLine(rawLine, maxChars))
            {
                if (y > page.Height.Point - margin)
                {
                    graphics.Dispose();
                    page = document.AddPage();
                    page.Size = PdfSharp.PageSize.A4;
                    graphics = XGraphics.FromPdfPage(page);
                    y = margin;
                }

                graphics.DrawString(line, font, XBrushes.Black, new XRect(margin, y, page.Width.Point - margin * 2, lineHeight), XStringFormats.TopLeft);
                y += lineHeight;
            }
        }

        graphics.Dispose();
        using var output = new MemoryStream();
        document.Save(output);
        return output.ToArray();
    }

    private static IEnumerable<string> WrapLine(string line, int maxChars)
    {
        if (string.IsNullOrEmpty(line)) { yield return string.Empty; yield break; }

        for (var i = 0; i < line.Length; i += maxChars)
            yield return line.Substring(i, Math.Min(maxChars, line.Length - i));
    }

    private Task RunTool(string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken, TimeSpan? timeout = null) =>
        _tools.RunCheckedAsync(executable, arguments, timeout, cancellationToken: cancellationToken);

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];
}
