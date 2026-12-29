using System.Diagnostics;
using System.Text;

namespace InteractionIntel.Api.Services;

/// <summary>The outcome of one external process run.</summary>
/// <param name="ExitCode">The process exit code, or -1 when it was killed for overrunning.</param>
/// <param name="StdOut">Captured standard output, capped at the requested size.</param>
/// <param name="StdErr">Captured standard error, capped at the requested size.</param>
/// <param name="TimedOut">True when the process overran its timeout and was killed.</param>
public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, bool TimedOut)
{
    public bool Succeeded => !TimedOut && ExitCode == 0;
}

/// <summary>
/// The one way this app starts an external program (LibreOffice, Chromium,
/// ghostscript, ffmpeg, docker…).
///
/// Every earlier call site had at least one of three bugs: it redirected stdout
/// and never read it (the child blocks once the pipe buffer fills, so a chatty
/// converter hangs forever), it read stderr to the end before stdout (a classic
/// pipe deadlock), or it waited with no timeout. This runner:
///   * drains stdout and stderr concurrently, always, keeping at most
///     <c>maxOutputChars</c> of each and discarding the rest;
///   * kills the whole process tree when the timeout passes or the caller's
///     token is cancelled;
///   * takes arguments as a list (ProcessStartInfo.ArgumentList), so nothing is
///     ever re-parsed by a shell and file names cannot inject flags.
/// </summary>
public static class ProcessRunner
{
    public const int DefaultMaxOutputChars = 256 * 1024;

    /// <exception cref="OperationCanceledException">The caller's token was cancelled (the process is killed first).</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">The executable could not be found or started.</exception>
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default,
        string? workingDirectory = null,
        IReadOnlyDictionary<string, string?>? environment = null,
        int maxOutputChars = DefaultMaxOutputChars)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            CreateNoWindow = true,
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        if (!string.IsNullOrEmpty(workingDirectory)) psi.WorkingDirectory = workingDirectory;
        if (environment != null)
            foreach (var (k, v) in environment)
            {
                if (v is null) psi.Environment.Remove(k);
                else psi.Environment[k] = v;
            }

        using var process = new Process { StartInfo = psi };
        if (!process.Start())
            throw new InvalidOperationException($"Could not start {fileName}.");

        // Start draining immediately — before waiting — so the child can never
        // block on a full pipe.
        var stdoutTask = DrainAsync(process.StandardOutput, maxOutputChars);
        var stderrTask = DrainAsync(process.StandardError, maxOutputChars);

        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, cancellationToken);

        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            if (cancellationToken.IsCancellationRequested)
            {
                await DrainQuietly(stdoutTask, stderrTask);
                throw;
            }
            timedOut = true;
        }

        // The streams close when the process (tree) exits; give them a moment
        // in case a grandchild still holds the pipe open.
        var (stdout, stderr) = await DrainQuietly(stdoutTask, stderrTask);
        return new ProcessResult(timedOut ? -1 : SafeExitCode(process), stdout, stderr, timedOut);
    }

    private static int SafeExitCode(Process p)
    {
        try { return p.ExitCode; } catch { return -1; }
    }

    private static void Kill(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
        catch { /* already gone */ }
    }

    private static async Task<(string, string)> DrainQuietly(Task<string> stdout, Task<string> stderr)
    {
        var all = Task.WhenAll(stdout, stderr);
        var finished = await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(5)));
        string Get(Task<string> t) => t.IsCompletedSuccessfully ? t.Result : string.Empty;
        if (finished != all) return (Get(stdout), Get(stderr));
        try { await all; } catch { /* reader faulted after kill — keep what we have */ }
        return (Get(stdout), Get(stderr));
    }

    private static async Task<string> DrainAsync(StreamReader reader, int max)
    {
        var sb = new StringBuilder();
        var buffer = new char[8192];
        int read;
        while ((read = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
        {
            var room = max - sb.Length;
            if (room > 0) sb.Append(buffer, 0, Math.Min(room, read));
            // Beyond the cap we keep reading and discard, so the child never blocks.
        }
        return sb.ToString();
    }
}
