using System.Collections.Concurrent;
using System.Net.Sockets;

namespace People.Api.Services.Atrium;

/// <summary>
/// Links into the other Atrium apps. Atrium opens a link to another app's
/// localhost address in the browser (launcher/main.js: any other origin goes to
/// shell.openExternal), so a link is simply http://localhost:&lt;port&gt;&lt;path&gt;.
/// Which port shows the app's screens depends on how Atrium runs it: from source
/// the Vite port answers, a published build serves them from the service port.
/// So the Vite port is tried first; the answer is remembered for 30 seconds.
/// Only the fixed ports of known apps on localhost are ever probed.
/// </summary>
public sealed class AppLinks
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<int, (bool Up, DateTime At)> _probes = new();

    /// <summary>Overridable for tests: whether something listens on localhost:port.</summary>
    public Func<int, bool> IsListening { get; set; } = Probe;

    public string? Url(string slug, string? path)
    {
        var app = AtriumApps.Find(slug);
        if (app is null) return null;
        var port = Up(app.FePort) ? app.FePort : app.BePort;
        return $"http://localhost:{port}{AtriumApps.SafePath(path) ?? app.HomePath}";
    }

    private bool Up(int port)
    {
        if (_probes.TryGetValue(port, out var p) && DateTime.UtcNow - p.At < CacheFor) return p.Up;
        var up = IsListening(port);
        _probes[port] = (up, DateTime.UtcNow);
        return up;
    }

    private static bool Probe(int port)
    {
        foreach (var host in new[] { "127.0.0.1", "::1" })
        {
            try
            {
                using var client = new TcpClient(host.Contains(':') ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork);
                if (client.ConnectAsync(host, port).Wait(TimeSpan.FromMilliseconds(250)) && client.Connected) return true;
            }
            catch (Exception ex) when (ex is SocketException or AggregateException) { }
        }
        return false;
    }
}
