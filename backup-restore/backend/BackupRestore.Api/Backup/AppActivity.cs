using System.Net;
using System.Net.Sockets;

namespace BackupRestore.Api.Backup;

/// <summary>
/// Is an app running? Two checks, either is enough:
///   • one of its ports answers on this computer (loopback only; a TCP connect, nothing is sent);
///   • a database in its folder is held open by another program (Windows refuses
///     to open it without sharing). An app that has started holds its database open.
/// A running app's folder must never be swapped under it.
/// </summary>
public sealed class AppActivity
{
    private readonly AtriumData _data;
    public AppActivity(AtriumData data) => _data = data;

    public sealed record State(bool Running, string? Reason);

    public async Task<State> CheckAsync(string slug, CancellationToken ct = default)
    {
        foreach (var port in _data.PortsOf(slug))
            if (await PortAnswersAsync(port, ct)) return new State(true, $"it answers on port {port}");
        var dir = _data.AppDirectory(slug);
        if (Directory.Exists(dir) && FirstLockedDatabase(dir) is { } locked)
            return new State(true, $"{Path.GetFileName(locked)} is in use");
        return new State(false, null);
    }

    internal static async Task<bool> PortAnswersAsync(int port, CancellationToken ct)
    {
        if (port is <= 0 or > 65535) return false;
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            using var client = new TcpClient(address.AddressFamily);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMilliseconds(600));
            try
            {
                await client.ConnectAsync(address, port, cts.Token);
                return true;
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                // not listening there
            }
        }
        return false;
    }

    /// <summary>The first database file (or its -wal) another program holds open, or null.</summary>
    internal static string? FirstLockedDatabase(string dir)
    {
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            var isDb = name.EndsWith(".db", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".db-wal", StringComparison.OrdinalIgnoreCase)
                       || name.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase);
            if (!isDb) continue;
            try
            {
                using var _ = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                return file;
            }
            catch (UnauthorizedAccessException)
            {
                return file;
            }
        }
        return null;
    }
}
