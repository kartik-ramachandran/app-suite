using System.Net;
using System.Text.RegularExpressions;
using JobHunt.Api.Services;
using JobHunt.Api.Services.Security;

namespace JobHunt.Api.Features;

/// <summary>
/// Reads a job ad from a link, through the guarded outbound client only, so a
/// URL can never reach this server's own network.
/// </summary>
public sealed partial class JobAdFetcher
{
    public const int MaxTextChars = 20_000;
    private const long MaxBytes = 3 * 1024 * 1024;

    private readonly IHttpClientFactory _http;
    private readonly ILogger<JobAdFetcher> _logger;

    public JobAdFetcher(IHttpClientFactory http, ILogger<JobAdFetcher> logger)
    {
        _http = http;
        _logger = logger;
    }

    /// <summary>The page's title and readable text. Throws <see cref="UserFacingException"/> with a reason on failure.</summary>
    public async Task<(string Title, string Text)> FetchAsync(string url, CancellationToken ct)
    {
        if (!OutboundHttp.TryValidateUrl(url, out var uri, out var error)) throw new UserFacingException(error);
        try
        {
            var client = _http.CreateClient(OutboundHttp.ClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd("text/html,text/plain;q=0.9");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                throw new UserFacingException($"The page answered {(int)response.StatusCode}. Paste the ad's text instead.");
            var type = response.Content.Headers.ContentType?.MediaType ?? "text/html";
            if (!type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) && !type.Contains("xhtml", StringComparison.OrdinalIgnoreCase))
                throw new UserFacingException("That link isn't a web page. Paste the ad's text instead.");
            var body = await OutboundHttp.ReadLimitedStringAsync(response, MaxBytes, ct);
            var (title, text) = type.Contains("html", StringComparison.OrdinalIgnoreCase) ? HtmlToText(body) : ("", Clean(body));
            if (text.Length < 40)
                throw new UserFacingException("That page had almost no readable text (it may need JavaScript). Paste the ad's text instead.");
            return (title, text.Length > MaxTextChars ? text[..MaxTextChars] : text);
        }
        catch (HttpRequestException ex) when (IsBlocked(ex))
        {
            throw new UserFacingException("That address is on a private or local network, so it can't be fetched.");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogInformation(ex, "Job ad fetch failed for {Host}", uri!.Host);
            throw new UserFacingException("Couldn't open that page. Paste the ad's text instead.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UserFacingException("That page took too long to answer. Paste the ad's text instead.");
        }
    }

    private static bool IsBlocked(Exception ex)
    {
        for (Exception? e = ex; e != null; e = e.InnerException)
            if (e.Message.StartsWith("Blocked request", StringComparison.Ordinal)) return true;
        return false;
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"<(script|style|noscript|svg|nav|header|footer|aside|form|iframe|template|button|select)\b[^>]*>.*?</\1\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex NonContent();

    [GeneratedRegex(@"<title\b[^>]*>(.*?)</title\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex TitleTag();

    [GeneratedRegex(@"<(?:br|/p|/div|/li|/h[1-6]|/tr|/section|/article|/ul|/ol|li|h[1-6])\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockTag();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"[ \t\u00a0]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLines();

    /// <summary>Readable text of an HTML page: scripts, styles and navigation removed, block breaks kept.</summary>
    public static (string Title, string Text) HtmlToText(string html)
    {
        var title = TitleTag().Match(html) is { Success: true } t ? Clean(WebUtility.HtmlDecode(AnyTag().Replace(t.Groups[1].Value, ""))) : "";
        var body = Comment().Replace(html, " ");
        body = NonContent().Replace(body, " ");
        body = TitleTag().Replace(body, " ");
        body = BlockTag().Replace(body, "\n");
        body = AnyTag().Replace(body, " ");
        return (title.Length > 200 ? title[..200] : title, Clean(WebUtility.HtmlDecode(body)));
    }

    private static string Clean(string text)
    {
        var lines = text.Replace("\r", "").Split('\n').Select(l => Spaces().Replace(l, " ").Trim());
        return BlankLines().Replace(string.Join("\n", lines), "\n\n").Trim();
    }
}
