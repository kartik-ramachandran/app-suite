using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using MoneyManager.Api.Services.Security;
using UglyToad.PdfPig;

namespace MoneyManager.Api.Services.Chat;

/// <summary>
/// Text and images out of uploaded or linked documents, for the main chat and
/// DocAgent. Unreadable documents are logged and yield nothing.
/// </summary>
public sealed class AttachmentExtractor
{
    private const int MaxCloudTextChars = 24_000;
    private const int MaxCloudBytes = 25 * 1024 * 1024;

    private readonly IHttpClientFactory _http;
    private readonly ILogger<AttachmentExtractor> _logger;

    public AttachmentExtractor(IHttpClientFactory http, ILogger<AttachmentExtractor> logger)
    {
        _http = http;
        _logger = logger;
    }

    /// <summary>Text of the pages that have any; embedded images of the pages that don't (scans).</summary>
    public (string Text, List<(byte[] Bytes, string Mime)> Images) ExtractPdf(byte[] bytes, string fileName)
    {
        var text = new StringBuilder();
        var images = new List<(byte[], string)>();
        try
        {
            using var doc = PdfDocument.Open(bytes);
            foreach (var page in doc.GetPages())
            {
                var pageText = page.Text?.Trim() ?? string.Empty;
                if (pageText.Length >= 20) { text.AppendLine(pageText); continue; }
                foreach (var img in page.GetImages())
                    if (img.TryGetPng(out var png) && png?.Length > 0)
                        images.Add((png, "image/png"));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PdfPig failed on {File}", fileName);
        }
        return (text.ToString(), images);
    }

    public (string Text, List<(byte[] Bytes, string Mime)> Images) ExtractDocx(byte[] bytes, string fileName)
    {
        var text = string.Empty;
        var images = new List<(byte[], string)>();
        try
        {
            using var stream = new MemoryStream(bytes);
            using var doc = WordprocessingDocument.Open(stream, false);
            var main = doc.MainDocumentPart;
            text = main?.Document?.Body?.InnerText?.Trim() ?? string.Empty;
            foreach (var part in main?.ImageParts ?? Enumerable.Empty<ImagePart>())
            {
                try
                {
                    var mime = part.ContentType ?? "image/png";
                    if (!mime.StartsWith("image/", StringComparison.Ordinal)) continue;
                    using var source = part.GetStream();
                    using var copy = new MemoryStream();
                    source.CopyTo(copy);
                    if (copy.Length > 0) images.Add((copy.ToArray(), mime));
                }
                catch (Exception ex) { _logger.LogDebug(ex, "Skipped an unreadable image in {File}", fileName); }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OpenXml failed on {File}", fileName);
        }
        return (text, images);
    }

    /// <summary>Text of a publicly shared Google Drive / OneDrive / web document, and a label for it. Both empty on failure.</summary>
    public async Task<(string Text, string Label)> FetchCloudAsync(string url, CancellationToken ct)
    {
        try
        {
            // Google Drive share links -> direct download. OneDrive redirects by itself.
            var drive = Regex.Match(url, @"drive\.google\.com/file/d/([^/]+)");
            var fetchUrl = drive.Success
                ? $"https://drive.google.com/uc?export=download&id={drive.Groups[1].Value}"
                : url;

            if (!OutboundHttp.TryValidateUrl(fetchUrl, out _, out var urlError))
                throw new InvalidOperationException(urlError);
            var client = _http.CreateClient(OutboundHttp.ClientName);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 GenPrompt-DocAgent/1.0");
            client.Timeout = TimeSpan.FromSeconds(30);

            using var response = await client.GetAsync(fetchUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            var mime = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "text/plain";
            var bytes = await OutboundHttp.ReadLimitedBytesAsync(response, MaxCloudBytes, ct);

            var text = mime == "application/pdf" ? ExtractPdf(bytes, url).Text
                : mime.Contains("wordprocessingml") ? ExtractDocx(bytes, url).Text
                : Encoding.UTF8.GetString(bytes);

            var label = drive.Success ? "Google Drive document"
                : Regex.IsMatch(url, @"1drv\.ms|onedrive") ? "OneDrive document"
                : $"Cloud document ({new Uri(url).Host})";
            return (text[..Math.Min(text.Length, MaxCloudTextChars)], label);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Failed to fetch cloud URL {Url}", url);
            return (string.Empty, string.Empty);
        }
    }
}
