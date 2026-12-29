using System.Runtime.InteropServices;
using System.Text;
using TaxPack.Api.Services;

namespace TaxPack.Api.Features;

/// <summary>
/// HTML to PDF in headless Chromium (Edge or Chrome), the renderer from
/// Atrium's PDF Services app. The HTML is this app's own (every value
/// HTML-encoded), but it is still treated as untrusted: it is sanitised, pinned
/// with a no-network Content-Security-Policy, rendered with JavaScript off, DNS
/// resolution mapped to nothing and a dead proxy, in a throwaway profile, and
/// the browser runs through <see cref="ProcessRunner"/> with a timeout.
/// </summary>
public sealed class PdfRenderer
{
    private readonly IConfiguration _config;
    public PdfRenderer(IConfiguration config) => _config = config;

    public string? BrowserPath()
    {
        var configured = _config["Tools:Browser:Path"];
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
        var candidates = new[]
        {
            "/usr/bin/chromium", "/usr/bin/chromium-browser", "/usr/bin/google-chrome", "/usr/bin/microsoft-edge",
            "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge",
            @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private const string RenderCsp =
        "default-src 'none'; img-src data:; font-src data:; style-src 'unsafe-inline' data:; " +
        "media-src 'none'; frame-src 'none'; child-src 'none'; object-src 'none'; script-src 'none'; " +
        "connect-src 'none'; form-action 'none'; base-uri 'none'";

    /// <summary>Strips anything that could load a resource, then pins a CSP and UTF-8. Public for tests.</summary>
    public static string SanitizeHtmlForRender(string html)
    {
        var sanitizer = new Ganss.Xss.HtmlSanitizer();
        foreach (var tag in new[] { "style", "html", "head", "body", "title", "main", "section", "header", "footer" })
            sanitizer.AllowedTags.Add(tag);
        foreach (var tag in new[] { "script", "iframe", "frame", "frameset", "object", "embed", "applet", "link", "meta", "base",
                                    "form", "input", "button", "textarea", "select", "portal", "audio", "video", "source", "track", "svg", "math" })
            sanitizer.AllowedTags.Remove(tag);
        sanitizer.AllowedAttributes.Add("class");
        sanitizer.AllowedSchemes.Clear();
        sanitizer.AllowedSchemes.Add("data");
        sanitizer.FilterUrl += (_, e) => e.SanitizedUrl = null;
        var clean = sanitizer.SanitizeDocument(html ?? string.Empty);
        var pin = $"<meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\"{RenderCsp}\">";
        var head = clean.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
        return head >= 0 ? clean.Insert(head + "<head>".Length, pin) : $"<!doctype html><html><head>{pin}</head><body>{clean}</body></html>";
    }

    /// <exception cref="UserFacingException">No browser on this computer, or it failed.</exception>
    public async Task<byte[]> RenderAsync(string html, CancellationToken ct)
    {
        var browser = BrowserPath() ?? throw new UserFacingException("No Edge or Chrome was found on this computer to make the PDF. Use Print instead, or download the CSV.");
        var temp = Directory.CreateTempSubdirectory("taxpack-pdf-");
        var page = Directory.CreateDirectory(Path.Combine(temp.FullName, "page"));
        var profile = Directory.CreateDirectory(Path.Combine(temp.FullName, "profile"));
        var input = Path.Combine(page.FullName, "input.html");
        var output = Path.Combine(temp.FullName, "summary.pdf");
        try
        {
            await File.WriteAllTextAsync(input, SanitizeHtmlForRender(html), new UTF8Encoding(false), ct);
            var settings = profile.CreateSubdirectory("Default");
            await File.WriteAllTextAsync(Path.Combine(settings.FullName, "Preferences"),
                """{"profile":{"default_content_setting_values":{"javascript":2}}}""", ct);
            var args = new List<string>
            {
                "--headless", "--disable-gpu", "--disable-dev-shm-usage", "--disable-extensions", "--disable-background-networking",
                "--disable-sync", "--no-first-run", "--no-default-browser-check", "--incognito",
                "--host-resolver-rules=MAP * ~NOTFOUND", "--proxy-server=http://127.0.0.1:9", "--proxy-bypass-list=<-loopback>",
                $"--user-data-dir={profile.FullName}", "--print-to-pdf-no-header", "--no-pdf-header-footer", $"--print-to-pdf={output}",
            };
            if (RunningAsRoot()) args.Insert(0, "--no-sandbox");
            args.Add(new Uri(input).AbsoluteUri);
            var result = await ProcessRunner.RunAsync(browser, args, TimeSpan.FromSeconds(90), ct);
            if (!File.Exists(output))
                throw new UserFacingException(result.TimedOut ? "Making the PDF took too long. Use Print instead, or download the CSV." : "The PDF could not be made on this computer. Use Print instead, or download the CSV.");
            return await File.ReadAllBytesAsync(output, ct);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new UserFacingException("The browser used to make PDFs could not be started. Use Print instead, or download the CSV.", ex);
        }
        finally
        {
            try { temp.Delete(true); } catch { /* the browser may still hold the profile briefly */ }
        }
    }

    private static bool RunningAsRoot()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return false;
        try { return geteuid() == 0; }
        catch { return string.Equals(Environment.UserName, "root", StringComparison.Ordinal); }
    }

    [DllImport("libc", SetLastError = false)]
    private static extern uint geteuid();
}
