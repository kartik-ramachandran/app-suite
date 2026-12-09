using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SignatureStudio.Api;

/// <summary>
/// Something you shortlisted: an email signature (Html) or a business card
/// (Html = front SVG, Back = back SVG, Size = "us" | "eu"), with the picture
/// it was made with. Entries saved before cards existed have no Kind: signatures.
/// </summary>
public record SavedSignature(string? Id, string Name, string? Style, string Html, string? ImageDataUrl, string? ForName, DateTimeOffset? SavedAt,
    string? Kind = "signature", string? Back = null, string? Size = null);

/// <summary>
/// The shortlist, in this app's own SQLite database on this computer — the
/// same arrangement as every app in the suite: Atrium passes
/// "Data Source=&lt;the app's data folder&gt;/app.db" (run alone, it's data/app.db
/// next to the app). A shortlist.json from earlier versions is imported once.
/// </summary>
public sealed class ShortlistStore
{
    private readonly string _connection;

    public ShortlistStore(IConfiguration config, IHostEnvironment env)
    {
        var cs = config.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(cs))
        {
            var dir = Path.Combine(env.ContentRootPath, "data");
            Directory.CreateDirectory(dir);
            cs = $"Data Source={Path.Combine(dir, "app.db")}";
        }
        var builder = new SqliteConnectionStringBuilder(cs);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(builder.DataSource))!);
        _connection = builder.ToString();

        using var db = Open();
        Run(db, """
            CREATE TABLE IF NOT EXISTS Shortlist (
              Id TEXT PRIMARY KEY,
              Kind TEXT NOT NULL DEFAULT 'signature',
              Name TEXT NOT NULL,
              Style TEXT,
              Html TEXT NOT NULL,
              Back TEXT,
              Size TEXT,
              ImageDataUrl TEXT,
              ForName TEXT,
              SavedAt TEXT NOT NULL
            )
            """);
        ImportJson(Path.GetDirectoryName(Path.GetFullPath(builder.DataSource))!);
    }

    public List<SavedSignature> All()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Id, Name, Style, Html, ImageDataUrl, ForName, SavedAt, Kind, Back, Size FROM Shortlist ORDER BY SavedAt DESC";
        using var r = cmd.ExecuteReader();
        var list = new List<SavedSignature>();
        while (r.Read())
            list.Add(new SavedSignature(r.GetString(0), r.GetString(1), Text(r, 2), r.GetString(3), Text(r, 4), Text(r, 5),
                DateTimeOffset.Parse(r.GetString(6)), Text(r, 7) ?? "signature", Text(r, 8), Text(r, 9)));
        return list;
    }

    public SavedSignature Add(SavedSignature sig)
    {
        var saved = sig with { Id = Guid.NewGuid().ToString("n")[..12], SavedAt = DateTimeOffset.Now, Kind = sig.Kind ?? "signature" };
        using var db = Open();
        Insert(db, saved);
        return saved;
    }

    public bool Remove(string id)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM Shortlist WHERE Id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    private static void Insert(SqliteConnection db, SavedSignature s)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO Shortlist (Id, Kind, Name, Style, Html, Back, Size, ImageDataUrl, ForName, SavedAt)
            VALUES ($id, $kind, $name, $style, $html, $back, $size, $image, $for, $at)
            """;
        cmd.Parameters.AddWithValue("$id", s.Id);
        cmd.Parameters.AddWithValue("$kind", s.Kind ?? "signature");
        cmd.Parameters.AddWithValue("$name", s.Name);
        cmd.Parameters.AddWithValue("$style", (object?)s.Style ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$html", s.Html);
        cmd.Parameters.AddWithValue("$back", (object?)s.Back ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$size", (object?)s.Size ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$image", (object?)s.ImageDataUrl ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$for", (object?)s.ForName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$at", (s.SavedAt ?? DateTimeOffset.Now).ToString("o"));
        cmd.ExecuteNonQuery();
    }

    /// <summary>Earlier versions kept the shortlist in shortlist.json; bring it in once.</summary>
    private void ImportJson(string dir)
    {
        var file = Path.Combine(dir, "shortlist.json");
        if (!File.Exists(file)) return;
        try
        {
            var old = JsonSerializer.Deserialize<List<SavedSignature>>(File.ReadAllText(file), new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
            using var db = Open();
            foreach (var s in old.Where(s => !string.IsNullOrWhiteSpace(s.Html)))
                Insert(db, s with { Id = s.Id ?? Guid.NewGuid().ToString("n")[..12], Kind = s.Kind ?? "signature" });
            File.Move(file, file + ".imported", overwrite: true);
        }
        catch (JsonException) { /* unreadable: leave it be */ }
    }

    private static void Run(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static string? Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
