using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LocalModels.Api.Ollama;

/// <summary>
/// The Ollama this app manages: the same one Atrium points every app at.
///
/// Atrium starts each app with, when "Use a local model (Ollama)" is on in its
/// Settings: Ollama__Enabled=true, Ollama__BaseUrl (blank = http://localhost:11434)
/// and Ollama__Model. This app reads the same keys, so it always manages the
/// Ollama the other apps use. It manages it even while the apps' use of Ollama is
/// off: pulling a model first is how one gets ready to turn it on.
///
/// Only an address on this computer (localhost / 127.0.0.1 / [::1]) is ever
/// called: anything else is refused, so this app can't be pointed at the network.
/// </summary>
public sealed partial class OllamaSettings
{
    public const string DefaultUrl = "http://localhost:11434";

    public OllamaSettings(IConfiguration config)
    {
        AppsUseOllama = bool.TryParse(config["Ollama:Enabled"], out var on) && on;
        var raw = string.IsNullOrWhiteSpace(config["Ollama:BaseUrl"]) ? DefaultUrl : config["Ollama:BaseUrl"]!.Trim();
        BaseUrl = raw.TrimEnd('/');
        if (BaseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) BaseUrl = BaseUrl[..^3];
        AppsModel = string.IsNullOrWhiteSpace(config["Ollama:Model"]) ? null : config["Ollama:Model"]!.Trim();
        Problem = Check(BaseUrl, out var uri);
        BaseUri = uri;
    }

    /// <summary>True when Atrium has the apps use Ollama.</summary>
    public bool AppsUseOllama { get; }
    /// <summary>The model Atrium gives the apps (Ollama__Model), or null for their default.</summary>
    public string? AppsModel { get; }
    public string BaseUrl { get; }
    /// <summary>Null when the address may not be called.</summary>
    public Uri? BaseUri { get; }
    /// <summary>Why the address can't be used, or null.</summary>
    public string? Problem { get; }

    internal static string? Check(string url, out Uri? uri)
    {
        uri = null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(u.UserInfo) || !string.IsNullOrEmpty(u.Query) || !string.IsNullOrEmpty(u.Fragment))
            return "The Ollama address in Atrium's settings isn't valid.";
        if (!IsLoopback(u.Host)) return "Only an Ollama on this computer (localhost) can be managed here.";
        uri = new Uri(u.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
        return null;
    }

    internal static bool IsLoopback(string host)
    {
        host = host.Trim('[', ']');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:/-]{0,199}$")]
    private static partial Regex ModelName();

    /// <summary>An Ollama model name such as llama3.2, qwen2.5:7b or library/mistral:latest.</summary>
    public static bool ValidModel(string? name) => name != null && ModelName().IsMatch(name) && !name.Contains("..");
}

/// <summary>
/// "Use for all apps": the model chosen here, written to
/// &lt;APP_DATA_DIR&gt;/use-for-all-apps.json for Atrium to read. This app can't change
/// Atrium's settings itself (they are the launcher's, sealed in its own folder);
/// Atrium picks the file up and passes the model to every app as Ollama__Model.
/// </summary>
public sealed class DefaultModelFile
{
    public const string FileName = "use-for-all-apps.json";

    public sealed record Choice(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("baseUrl")] string BaseUrl,
        [property: JsonPropertyName("savedAt")] DateTime SavedAt);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public DefaultModelFile(IConfiguration config, IHostEnvironment env)
    {
        var own = config["APP_DATA_DIR"];
        Directory = Path.GetFullPath(string.IsNullOrWhiteSpace(own) ? Path.Combine(env.ContentRootPath, "app-data") : own);
    }

    public string Directory { get; }
    public string FilePath => Path.Combine(Directory, FileName);

    public Choice? Read()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var c = JsonSerializer.Deserialize<Choice>(File.ReadAllText(FilePath));
            return c != null && OllamaSettings.ValidModel(c.Model) ? c : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public Choice Write(string model, string baseUrl)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var choice = new Choice(model, baseUrl, DateTime.UtcNow);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(choice, Json));
        File.Move(tmp, FilePath, overwrite: true);
        return choice;
    }

    public bool Clear()
    {
        if (!File.Exists(FilePath)) return false;
        File.Delete(FilePath);
        return true;
    }
}
