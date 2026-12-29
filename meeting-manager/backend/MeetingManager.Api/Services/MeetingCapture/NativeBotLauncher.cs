namespace MeetingManager.Api.Services.MeetingCapture;

/// <summary>
/// Starts one meeting-bot container for one meeting.
///
/// Selected by <c>MeetingBot:Launcher</c>:
///
///   "none" (default) -- the native bot is unavailable and says why; tab capture
///     and every other source keep working.
///
///   "docker" -- a machine with a Docker daemon. Each meeting gets
///     <c>docker run -d --rm</c> of <c>MeetingBot:Image</c> (default
///     "genprompt-meetingbot:local", built from meetingbot/).
///
/// The bot posts what it records back to <c>API_BASE</c>: <c>MeetingBot:ApiBase</c>
/// if set, otherwise <c>App:PublicUrl</c>. From inside a container "localhost" is
/// the container itself, so on a single Docker host set MeetingBot:ApiBase to
/// something like http://host.docker.internal:5220.
/// </summary>
public class NativeBotLauncher
{
    public const string DefaultImage = "genprompt-meetingbot:local";

    private readonly IConfiguration _config;
    private readonly ILogger<NativeBotLauncher> _logger;

    public NativeBotLauncher(IConfiguration config, ILogger<NativeBotLauncher> logger)
    {
        _config = config;
        _logger = logger;
    }

    private string Launcher => (_config["MeetingBot:Launcher"] ?? "none").Trim().ToLowerInvariant();
    private bool UseDocker => Launcher == "docker";

    private string Image
    {
        get
        {
            var image = _config["MeetingBot:Image"];
            return string.IsNullOrWhiteSpace(image) ? DefaultImage : image.Trim();
        }
    }

    private string? ApiBase
    {
        get
        {
            foreach (var key in new[] { "MeetingBot:ApiBase", "MeetingBot:PublicBaseUrl", "App:PublicUrl" })
            {
                var v = _config[key];
                if (!string.IsNullOrWhiteSpace(v)) return v.Trim().TrimEnd('/');
            }
            return null;
        }
    }

    public bool CanLaunch => UseDocker && !string.IsNullOrWhiteSpace(ApiBase);

    public string? WhyNot
    {
        get
        {
            if (!UseDocker)
                return "The meeting bot is not enabled on this server. Set MeetingBot:Launcher=docker and build the meetingbot image.";
            if (string.IsNullOrWhiteSpace(ApiBase))
                return "The bot needs to know where to send what it records. Set MeetingBot:ApiBase (or App:PublicUrl).";
            return null;
        }
    }

    /// <param name="botName">What attendees see in the participant list.</param>
    /// <param name="maxMinutes">Leave the call after this long, whatever the calendar said.</param>
    public async Task<(bool Started, string? Message, string? Handle)> LaunchAsync(
        string meetingId,
        string meetingUrl,
        string botToken,
        string botName,
        int maxMinutes,
        CancellationToken ct = default)
    {
        if (!CanLaunch) return (false, WhyNot, null);

        var env = new Dictionary<string, string>
        {
            ["MEETING_ID"] = meetingId,
            ["MEETING_URL"] = meetingUrl,
            ["API_BASE"] = ApiBase!,
            ["BOT_TOKEN"] = botToken,
            ["BOT_NAME"] = botName,
            ["MAX_MINUTES"] = maxMinutes.ToString(),
        };

        return await LaunchDockerAsync(meetingId, env, ct);
    }

    /// <summary>Best-effort: the bot normally leaves (and its --rm container goes) on its own.</summary>
    public async Task StopAsync(string? handle, CancellationToken ct = default)
    {
        if (!UseDocker || string.IsNullOrWhiteSpace(handle) || !handle.StartsWith("meetingbot-", StringComparison.Ordinal))
            return;
        try
        {
            var result = await ProcessRunner.RunAsync("docker", new[] { "stop", "--time", "20", handle },
                TimeSpan.FromSeconds(40), ct);
            if (!result.Succeeded)
                _logger.LogInformation("docker stop {Handle} returned {Code}: {Error}", handle, result.ExitCode, Trim(result.StdErr));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not stop bot container {Handle}", handle);
        }
    }

    // ── Docker ───────────────────────────────────────────────────────────────

    private async Task<(bool, string?, string?)> LaunchDockerAsync(
        string meetingId, Dictionary<string, string> env, CancellationToken ct)
    {
        var safeId = new string(meetingId.Where(char.IsLetterOrDigit).Take(12).ToArray());
        var name = $"meetingbot-{(safeId.Length > 0 ? safeId : Guid.NewGuid().ToString("N")[..12])}";
        var args = new List<string> { "run", "-d", "--rm", "--name", name };
        foreach (var kv in env) { args.Add("-e"); args.Add($"{kv.Key}={kv.Value}"); }
        args.Add(Image);

        try
        {
            var result = await ProcessRunner.RunAsync("docker", args, TimeSpan.FromSeconds(60), ct);
            if (!result.Succeeded)
            {
                _logger.LogError("docker run for meeting {Meeting} failed ({Code}, timedOut={TimedOut}): {Error}",
                    meetingId, result.ExitCode, result.TimedOut, Trim(result.StdErr));
                return (false, "The bot container could not be started. Check that Docker is running and the meetingbot image is built.", null);
            }

            return (true, null, name);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not run the bot container for {Meeting}", meetingId);
            return (false, "Could not run the bot container. Is Docker installed and on PATH?", null);
        }
    }

    private static string Trim(string s) => s.Length > 400 ? s[..400] : s;
}
