using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig;
using Cosmos.Api.Data;

namespace Cosmos.Api.Services;

/// <summary>
/// Reads folders on this computer into the knowledge graph: every document in
/// them becomes a note, clustered under its folder. Markdown keeps its
/// [[links]] and #tags, so an Obsidian vault comes through as its own graph.
///
/// Which folders: knowledge-folders.json next to this app's database, written
/// by Atrium's Settings → Knowledge ({ "folders": ["C:\\…", …] }). A change to
/// that file starts a read; so does POST /api/knowledge/folders/scan, and a
/// re-read every 20 minutes. Only files that changed since the last read are
/// read again (knowledge-folders-index.json), and notes whose file is gone —
/// or whose folder was removed from the list — are taken out of the graph.
/// Progress is written to knowledge-folders-status.json for Atrium to show.
/// Files are only ever read, never changed.
/// </summary>
public class KnowledgeFolderScanner : BackgroundService
{
    private const int MaxFiles = 20000;
    private const long MaxFileBytes = 25L * 1024 * 1024;
    private const int MaxEnrich = 40;
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(20);
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".md", ".markdown", ".txt", ".text", ".pdf", ".docx", ".html", ".htm", ".csv", ".rst", ".org", ".tex" };
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
        { "node_modules", ".git", ".svn", ".hg", ".obsidian", ".trash", "bin", "obj", ".venv", "venv", "__pycache__", ".idea", ".vs", ".vscode", "dist", "build", "$RECYCLE.BIN", "System Volume Information" };
    private static readonly Regex FrontMatter = new(@"\A---\s*\n.*?\n---\s*\n", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex HtmlTags = new(@"<script[\s\S]*?</script>|<style[\s\S]*?</style>|<[^>]+>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<KnowledgeFolderScanner> _logger;
    private readonly string _dir;
    private readonly SemaphoreSlim _wake = new(0);
    private FileSystemWatcher? _watcher;
    private volatile bool _running;
    private Status _status = new();

    public KnowledgeFolderScanner(IServiceScopeFactory scopes, IWebHostEnvironment env, ILogger<KnowledgeFolderScanner> logger)
    {
        _scopes = scopes;
        _logger = logger;
        var dataDir = Environment.GetEnvironmentVariable("APP_DATA_DIR");
        _dir = string.IsNullOrWhiteSpace(dataDir) ? Path.Combine(env.ContentRootPath, "data") : dataDir;
        Directory.CreateDirectory(_dir);
        _status = ReadJson<Status>(StatusPath) ?? new Status();
        _status.Running = false;
    }

    private string ConfigPath => Path.Combine(_dir, "knowledge-folders.json");
    private string StatusPath => Path.Combine(_dir, "knowledge-folders-status.json");
    private string IndexPath => Path.Combine(_dir, "knowledge-folders-index.json");

    public class Config { public List<string> Folders { get; set; } = new(); }
    public class FolderStatus
    {
        public string Path { get; set; } = "";
        public bool Exists { get; set; }
        public int Files { get; set; }
        public string? Error { get; set; }
    }
    public class Status
    {
        public bool Running { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        public int FilesFound { get; set; }
        public int FilesRead { get; set; }
        public int Added { get; set; }
        public int Removed { get; set; }
        public string? Current { get; set; }
        public string? Message { get; set; }
        public List<FolderStatus> Folders { get; set; } = new();
    }

    public Status Current => _status;
    public void RequestScan() => _wake.Release();

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        // A change to the folder list (Atrium writes it) starts a read.
        try
        {
            _watcher = new FileSystemWatcher(_dir, "knowledge-folders.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += (_, _) => RequestScan();
            _watcher.Created += (_, _) => RequestScan();
            _watcher.Renamed += (_, _) => RequestScan();
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Folder watcher unavailable"); }

        await Task.Delay(TimeSpan.FromSeconds(8), stop); // let the app finish starting
        while (!stop.IsCancellationRequested)
        {
            try { await ScanAsync(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Reading knowledge folders failed");
                _status.Running = false;
                _status.Message = "Reading the folders stopped part-way. It will try again shortly.";
                WriteJson(StatusPath, _status);
            }
            try { await _wake.WaitAsync(Every, stop); } catch (OperationCanceledException) { break; }
            await Task.Delay(1500, stop); // several saves of the list in a row → one read
            while (_wake.CurrentCount > 0) await _wake.WaitAsync(stop);
        }
    }

    private async Task ScanAsync(CancellationToken stop)
    {
        var config = ReadJson<Config>(ConfigPath) ?? new Config();
        var folders = config.Folders.Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => Path.GetFullPath(f.Trim())).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PromptDbContext>();
        var weaver = scope.ServiceProvider.GetRequiredService<KnowledgeWeaverService>();

        // Local mode has one owner; the notes are theirs.
        var userId = await db.Users.Where(u => u.Email == "owner@local.invalid").Select(u => u.Id).FirstOrDefaultAsync(stop)
                     ?? await db.Users.OrderBy(u => u.CreatedAt).Select(u => u.Id).FirstOrDefaultAsync(stop);
        if (userId is null)
        {
            _status = new Status { Message = "Open the knowledge graph once, then your folders are read." };
            WriteJson(StatusPath, _status);
            return;
        }

        // Earlier reads linked every file to a star for its folder; take those
        // links (and the folder stars) away — folders are shown by colour now.
        var folderLabels = await db.KnowledgeNodes
            .Where(n => n.UserId == userId && n.SourceModule != null && n.SourceModule.StartsWith("folder:"))
            .Select(n => n.SourceModule!).Distinct().ToListAsync(stop);
        foreach (var label in folderLabels.Select(KnowledgeWeaverService.LabelFor).Distinct())
        {
            var hub = await db.KnowledgeNodes.FirstOrDefaultAsync(n => n.UserId == userId && n.Kind == "tag" && n.SourceModule == "cosmos" && n.Title == label, stop);
            if (hub is null) continue;
            var hubLinks = await db.KnowledgeLinks
                .Where(l => (l.TargetId == hub.Id || l.SourceId == hub.Id) && db.KnowledgeNodes.Any(n => (n.Id == l.SourceId || n.Id == l.TargetId) && n.SourceModule != null && n.SourceModule.StartsWith("folder:")))
                .ToListAsync(stop);
            db.KnowledgeLinks.RemoveRange(hubLinks);
            await db.SaveChangesAsync(stop);
            if (!await db.KnowledgeLinks.AnyAsync(l => l.SourceId == hub.Id || l.TargetId == hub.Id, stop))
            {
                db.KnowledgeNodes.Remove(hub);
                await db.SaveChangesAsync(stop);
            }
        }

        _running = true;
        _status = new Status { Running = true, StartedAt = DateTime.UtcNow, Folders = folders.Select(f => new FolderStatus { Path = f }).ToList() };
        WriteJson(StatusPath, _status);

        var index = ReadJson<Dictionary<string, string>>(IndexPath) ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var newIndex = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existingRefs = (await db.KnowledgeNodes
                .Where(n => n.UserId == userId && n.SourceRef != null && n.SourceRef.StartsWith("file:"))
                .Select(n => n.SourceRef!).ToListAsync(stop))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = new List<Guid>();
        var total = 0;

        foreach (var fs in _status.Folders)
        {
            fs.Exists = Directory.Exists(fs.Path);
            if (!fs.Exists) { fs.Error = "This folder can't be found. Was it moved, or is the drive unplugged?"; continue; }
            var module = "folder:" + (Path.GetFileName(fs.Path.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : fs.Path);
            foreach (var file in EnumerateFiles(fs.Path))
            {
                stop.ThrowIfCancellationRequested();
                if (total >= MaxFiles) { _status.Message = $"Stopped at {MaxFiles:N0} files. Remove a very large folder, or add smaller ones."; break; }
                total++; fs.Files++;
                _status.FilesFound = total;
                var key = "file:" + file;
                seen.Add(key);
                FileInfo info;
                try { info = new FileInfo(file); } catch { continue; }
                var stamp = $"{info.LastWriteTimeUtc.Ticks}:{info.Length}";
                newIndex[file] = stamp;
                if (index.TryGetValue(file, out var was) && was == stamp && existingRefs.Contains(key)) continue;

                _status.Current = file;
                if (_status.FilesRead % 20 == 0) WriteJson(StatusPath, _status);
                string text;
                try { text = await ReadTextAsync(info, stop); }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Couldn't read {File}", file);
                    newIndex.Remove(file); // try again next time
                    continue;
                }
                _status.FilesRead++;
                var title = Path.GetFileNameWithoutExtension(file);
                if (string.IsNullOrWhiteSpace(text) && info.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                    text = "(A scanned PDF with no text layer. Run it through PDF Services' OCR to make it readable.)";
                var id = await weaver.CaptureAsync(userId, title, text, module, "fetched", key, enrich: false);
                if (id is Guid g)
                {
                    if (!existingRefs.Contains(key)) { _status.Added++; if (text.Length >= 200) fresh.Add(g); }
                    existingRefs.Add(key);
                }
            }
        }

        // Files deleted from a folder, and folders taken off the list, leave the graph.
        var gone = existingRefs.Where(r => !seen.Contains(r)).ToList();
        var goneFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var batch in gone.Chunk(200))
        {
            var refs = batch.ToList();
            var nodes = await db.KnowledgeNodes.Where(n => n.UserId == userId && n.SourceRef != null && refs.Contains(n.SourceRef)).ToListAsync(stop);
            foreach (var n in nodes)
                if (n.SourceModule?.StartsWith("folder:") == true) goneFolders.Add(KnowledgeWeaverService.LabelFor(n.SourceModule));
            var ids = nodes.Select(n => n.Id).ToList();
            db.KnowledgeLinks.RemoveRange(await db.KnowledgeLinks.Where(l => ids.Contains(l.SourceId) || ids.Contains(l.TargetId)).ToListAsync(stop));
            db.KnowledgeNodes.RemoveRange(nodes);
            await db.SaveChangesAsync(stop);
            _status.Removed += nodes.Count;
        }
        // What those notes left behind with nothing attached — the folder's
        // cluster label, its #tags, [[links]] to notes that never existed — goes too.
        if (goneFolders.Count > 0)
        {
            var leftovers = await db.KnowledgeNodes
                .Where(n => n.UserId == userId && n.SourceModule == "cosmos" && n.SourceRef == null && n.Content == null
                            && !db.KnowledgeLinks.Any(l => l.SourceId == n.Id || l.TargetId == n.Id))
                .ToListAsync(stop);
            db.KnowledgeNodes.RemoveRange(leftovers);
            await db.SaveChangesAsync(stop);
        }

        WriteJson(IndexPath, newIndex);
        // A few new notes get AI concept links in the background, as app syncs do.
        if (fresh.Count > 0) weaver.QueueSequentialEnrichment(fresh.Take(MaxEnrich).ToList(), userId);

        _status.Running = false;
        _status.Current = null;
        _status.FinishedAt = DateTime.UtcNow;
        _status.Message ??= folders.Count == 0 ? null : $"Read {total:N0} files from {folders.Count} {(folders.Count == 1 ? "folder" : "folders")}.";
        WriteJson(StatusPath, _status);
        _running = false;
    }

    public bool IsRunning => _running;

    private static IEnumerable<string> EnumerateFiles(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> files = Array.Empty<string>(), dirs = Array.Empty<string>();
            try
            {
                var opts = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
                files = Directory.EnumerateFiles(dir, "*", opts).ToList();
                dirs = Directory.EnumerateDirectories(dir, "*", opts).ToList();
            }
            catch { /* unreadable folder */ }
            foreach (var f in files.Where(f => Extensions.Contains(Path.GetExtension(f))).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                yield return f;
            foreach (var d in dirs.OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                if (!SkipDirs.Contains(Path.GetFileName(d)) && !Path.GetFileName(d).StartsWith('.')) stack.Push(d);
        }
    }

    private static async Task<string> ReadTextAsync(FileInfo info, CancellationToken stop)
    {
        if (info.Length > MaxFileBytes) return $"(This file is {info.Length / 1048576} MB — too big to read into the graph.)";
        var ext = info.Extension.ToLowerInvariant();
        string text;
        if (ext == ".pdf")
        {
            using var pdf = PdfDocument.Open(info.FullName);
            var sb = new StringBuilder();
            foreach (var page in pdf.GetPages())
            {
                sb.AppendLine(string.Join(" ", page.GetWords().Select(w => w.Text)));
                if (sb.Length > 40000) break;
            }
            text = sb.ToString();
        }
        else if (ext == ".docx")
        {
            using var doc = WordprocessingDocument.Open(info.FullName, false);
            var body = doc.MainDocumentPart?.Document?.Body;
            text = body is null ? "" : string.Join("\n", body.Elements<DocumentFormat.OpenXml.Wordprocessing.Paragraph>().Select(p => p.InnerText));
        }
        else
        {
            // FileShare.ReadWrite: a note open in another app can still be read.
            await using var fs = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            text = await reader.ReadToEndAsync(stop);
            if (ext is ".md" or ".markdown") text = FrontMatter.Replace(text, "");
            if (ext is ".html" or ".htm") text = System.Net.WebUtility.HtmlDecode(HtmlTags.Replace(text, " "));
        }
        text = Regex.Replace(text.Replace("\r\n", "\n"), @"\n{3,}", "\n\n").Trim();
        return text.Length > 20000 ? text[..20000] + "…" : text;
    }

    private static T? ReadJson<T>(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : default; }
        catch { return default; }
    }

    private static void WriteJson(string path, object value)
    {
        try
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
            File.Move(tmp, path, overwrite: true);
        }
        catch { /* status is best effort */ }
    }

    public override void Dispose()
    {
        _watcher?.Dispose();
        base.Dispose();
    }
}
