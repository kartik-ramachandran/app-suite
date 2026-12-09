using System.Text.Json;

namespace SignatureStudio.Api;

/// <summary>A signature you shortlisted: the design, the details it was made from, and its image.</summary>
public record SavedSignature(string? Id, string Name, string? Style, string Html, string? ImageDataUrl, string? ForName, DateTimeOffset? SavedAt);

/// <summary>
/// The shortlist, kept as one JSON file in the app's data folder on this
/// computer (the folder Atrium gives each app; next to the app when run alone).
/// </summary>
public sealed class ShortlistStore
{
    private readonly string _file;
    private readonly object _lock = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public ShortlistStore(IConfiguration config, IHostEnvironment env)
    {
        // Atrium passes "Data Source=<its folder for this app>/app.db"; the shortlist lives beside it.
        var cs = config.GetConnectionString("DefaultConnection") ?? "";
        var dbPath = cs.Split(';').Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase))?["Data Source=".Length..];
        var dir = !string.IsNullOrWhiteSpace(dbPath) ? Path.GetDirectoryName(Path.GetFullPath(dbPath))! : Path.Combine(env.ContentRootPath, "data");
        Directory.CreateDirectory(dir);
        _file = Path.Combine(dir, "shortlist.json");
    }

    public List<SavedSignature> All()
    {
        lock (_lock) return Load().OrderByDescending(s => s.SavedAt).ToList();
    }

    public SavedSignature Add(SavedSignature sig)
    {
        lock (_lock)
        {
            var list = Load();
            var saved = sig with { Id = Guid.NewGuid().ToString("n")[..12], SavedAt = DateTimeOffset.Now };
            list.Add(saved);
            Save(list);
            return saved;
        }
    }

    public bool Remove(string id)
    {
        lock (_lock)
        {
            var list = Load();
            var removed = list.RemoveAll(s => s.Id == id) > 0;
            if (removed) Save(list);
            return removed;
        }
    }

    private List<SavedSignature> Load()
    {
        if (!File.Exists(_file)) return [];
        try { return JsonSerializer.Deserialize<List<SavedSignature>>(File.ReadAllText(_file), Json) ?? []; }
        catch (JsonException) { return []; }
    }

    // Write to a temporary file and swap it in, so a crash never leaves half a file.
    private void Save(List<SavedSignature> list)
    {
        var tmp = _file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(list, Json));
        File.Move(tmp, _file, overwrite: true);
    }
}
