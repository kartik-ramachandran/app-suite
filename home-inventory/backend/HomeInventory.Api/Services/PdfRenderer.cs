using System.Runtime.InteropServices;
using System.Text;

namespace HomeInventory.Api.Services;

/// <summary>
/// HTML to PDF in headless Chromium (Chrome, Chromium or Edge), the way PDF
/// Services does it (pdf-services/backend/PdfAI.API/Services/DocumentConversionService.cs),
/// copied here so this app doesn't depend on it.
///
/// The page is this app's own report, built from HTML-escaped text and data:image
/// photos, but the browser is still locked down as if it were untrusted: a
/// Content-Security-Policy that allows only inline styles and data: images,
/// JavaScript blocked in a throwaway profile, no network (every host resolves to
/// nothing and requests go to a dead proxy), and the page alone in a fresh temp
/// folder. Started through ProcessRunner (argument list, timeout, both pipes drained).
/// When no browser is installed, <see cref="IsAvailable"/> is false and the caller
/// offers the printable HTML report instead.
/// </summary>
public sealed class PdfRenderer
{
    private readonly IConfiguration _config;
    private readonly ILogger<PdfRenderer> _logger;
    public PdfRenderer(IConfiguration config, ILogger<PdfRenderer> logger) { _config = config; _logger = logger; }

    private const string Csp = "default-src 'none'; img-src data:; font-src data:; style-src 'unsafe-inline'; script-src 'none'; " +
                               "connect-src 'none'; frame-src 'none'; object-src 'none'; form-action 'none'; base-uri 'none'";

    public string? BrowserPath()
    {
        var configured = _config["Tools:Browser:Path"];
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
        string[] candidates =
        [
            "/usr/bin/chromium", "/usr/bin/chromium-browser", "/usr/bin/google-chrome", "/usr/bin/microsoft-edge",
            "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
            "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge",
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    public bool IsAvailable => BrowserPath() != null;

    /// <summary>The page with the CSP pinned in its head.</summary>
    public static string Pin(string html)
    {
        var pin = $"<meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\"{Csp}\">";
        var head = html.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
        return head >= 0 ? html.Insert(head + "<head>".Length, pin) : $"<!doctype html><html><head>{pin}</head><body>{html}</body></html>";
    }

    /// <exception cref="InvalidOperationException">No browser, or it didn't produce a PDF.</exception>
    public async Task<byte[]> RenderAsync(string html, CancellationToken ct)
    {
        var browser = BrowserPath() ?? throw new InvalidOperationException("No Chrome, Chromium or Edge found.");
        var temp = Directory.CreateTempSubdirectory("atrium-inventory-pdf-");
        try
        {
            var page = Directory.CreateDirectory(Path.Combine(temp.FullName, "page"));
            var profile = Directory.CreateDirectory(Path.Combine(temp.FullName, "profile"));
            var input = Path.Combine(page.FullName, "report.html");
            var output = Path.Combine(temp.FullName, "report.pdf");
            await File.WriteAllTextAsync(input, Pin(html), new UTF8Encoding(false), ct);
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
            {
                _logger.LogWarning("Browser PDF export failed (exit {Code}, timed out {TimedOut})", result.ExitCode, result.TimedOut);
                throw new InvalidOperationException("The browser didn't produce a PDF.");
            }
            return await File.ReadAllBytesAsync(output, ct);
        }
        finally
        {
            try { temp.Delete(true); } catch (IOException) { /* the browser may still hold the profile briefly */ } catch (UnauthorizedAccessException) { }
        }
    }

    private static bool RunningAsRoot()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return false;
        try { return geteuid() == 0; }
        catch (DllNotFoundException) { return string.Equals(Environment.UserName, "root", StringComparison.Ordinal); }
    }

    [DllImport("libc", SetLastError = false)]
    private static extern uint geteuid();
}
