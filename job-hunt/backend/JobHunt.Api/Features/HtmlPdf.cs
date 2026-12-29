using System.Text;
using JobHunt.Api.Services;

namespace JobHunt.Api.Features;

/// <summary>
/// HTML to PDF with the Chrome, Chromium or Edge already on this computer, run
/// headless through <see cref="ProcessRunner"/> with JavaScript off (profile setting and CSP), every network
/// request refused (no DNS, a dead proxy) and a throwaway profile. The HTML is our
/// own, every value in it HTML-encoded (<see cref="CvExport.ToHtml"/>), and pinned
/// with a Content-Security-Policy that allows no resource at all.
/// </summary>
public sealed class HtmlPdf
{
    private const string Csp = "default-src 'none'; style-src 'unsafe-inline'; img-src data:; font-src data:; script-src 'none'; base-uri 'none'; form-action 'none'";
    private readonly IConfiguration _config;
    public HtmlPdf(IConfiguration config) => _config = config;

    public string? BrowserPath()
    {
        var configured = _config["Tools:Browser:Path"];
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
        string[] candidates =
        [
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
            "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge",
            "/usr/bin/chromium", "/usr/bin/chromium-browser", "/usr/bin/google-chrome", "/usr/bin/microsoft-edge",
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    public static string Pin(string html)
    {
        var meta = $"<meta http-equiv=\"Content-Security-Policy\" content=\"{Csp}\">";
        var i = html.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
        return i >= 0 ? html.Insert(i + "<head>".Length, meta) : meta + html;
    }

    /// <exception cref="UserFacingException">No browser, or it failed.</exception>
    public async Task<byte[]> RenderAsync(string html, CancellationToken ct)
    {
        var browser = BrowserPath() ?? throw new UserFacingException("PDF export needs Chrome, Chromium or Edge on this computer. Download the Word file instead.");
        var work = Directory.CreateTempSubdirectory("jobhunt-pdf-");
        try
        {
            var input = Path.Combine(work.FullName, "page.html");
            var output = Path.Combine(work.FullName, "out.pdf");
            var profile = Directory.CreateDirectory(Path.Combine(work.FullName, "profile")).FullName;
            await File.WriteAllTextAsync(input, Pin(html), new UTF8Encoding(false), ct);
            // JavaScript off in the throwaway profile (a --blink-settings switch stops Edge printing at all).
            var settings = Directory.CreateDirectory(Path.Combine(profile, "Default")).FullName;
            await File.WriteAllTextAsync(Path.Combine(settings, "Preferences"), """{"profile":{"default_content_setting_values":{"javascript":2}}}""", ct);
            var args = new List<string>
            {
                "--headless", "--disable-gpu", "--disable-extensions", "--disable-background-networking", "--disable-sync",
                "--no-first-run", "--no-default-browser-check", "--incognito",
                "--host-resolver-rules=MAP * ~NOTFOUND", "--proxy-server=http://127.0.0.1:9",
                $"--user-data-dir={profile}", "--no-pdf-header-footer", "--print-to-pdf-no-header",
                $"--print-to-pdf={output}", new Uri(input).AbsoluteUri,
            };
            var result = await ProcessRunner.RunAsync(browser, args, TimeSpan.FromSeconds(60), ct);
            if (!File.Exists(output))
                throw new UserFacingException(result.TimedOut ? "The browser took too long to make the PDF. Download the Word file instead." : "The browser couldn't make the PDF. Download the Word file instead.");
            return await File.ReadAllBytesAsync(output, ct);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new UserFacingException("The browser for PDF export couldn't be started. Download the Word file instead.");
        }
        finally
        {
            try { work.Delete(true); } catch { /* the browser may still hold the profile for a moment */ }
        }
    }
}
