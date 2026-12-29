using Microsoft.Data.Sqlite;

namespace TaxPack.Api.Data;

/// <summary>
/// Read-only access to another Atrium app's database. Every app keeps its
/// SQLite database at &lt;data root&gt;/&lt;app&gt;/app.db, side by side with this
/// one. The file is opened with Mode=ReadOnly and never written. A missing
/// database, table or column means "that app isn't set up yet": callers get
/// null / false and show a short note, never an error.
/// </summary>
public sealed class SiblingDb : IDisposable
{
    public const string OwnerEmail = "owner@local.invalid";

    private readonly SqliteConnection _conn;
    public string Slug { get; }

    private SiblingDb(string slug, SqliteConnection conn) { Slug = slug; _conn = conn; }

    /// <summary>The database file of a sibling app, or null when this app isn't run by Atrium.</summary>
    public static string? PathOf(IConfiguration config, string slug)
    {
        var root = AppData.SiblingsRoot(config);
        return root == null ? null : Path.Combine(root, slug, "app.db");
    }

    /// <summary>Open a sibling app's database read-only, or null when it doesn't exist (yet).</summary>
    public static SiblingDb? Open(IConfiguration config, string slug)
    {
        var path = PathOf(config, slug);
        return path == null ? null : OpenFile(slug, path);
    }

    public static SiblingDb? OpenFile(string slug, string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length == 0) return null;
        var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = false }.ToString();
        var conn = new SqliteConnection(cs);
        try { conn.Open(); }
        catch (SqliteException) { conn.Dispose(); return null; }
        return new SiblingDb(slug, conn);
    }

    /// <summary>Column names of a table (case-insensitive set), empty when the table doesn't exist.</summary>
    public HashSet<string> Columns(string table)
    {
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var c = _conn.CreateCommand();
            c.CommandText = "SELECT name FROM pragma_table_info($t)";
            c.Parameters.AddWithValue("$t", table);
            using var r = c.ExecuteReader();
            while (r.Read()) cols.Add(r.GetString(0));
        }
        catch (SqliteException) { cols.Clear(); }
        return cols;
    }

    public bool HasColumns(string table, params string[] columns)
    {
        var have = Columns(table);
        return have.Count > 0 && columns.All(have.Contains);
    }

    /// <summary>
    /// The id of that app's local-mode owner account. Under Atrium each app has
    /// one owner, created on first use; it is the same person as this app's
    /// owner, so only their rows are read. Null when the app has no owner yet.
    /// </summary>
    public string? OwnerId()
    {
        try
        {
            using var c = _conn.CreateCommand();
            c.CommandText = "SELECT CAST(Id AS TEXT) FROM Users WHERE Email = $e LIMIT 1";
            c.Parameters.AddWithValue("$e", OwnerEmail);
            return c.ExecuteScalar() as string;
        }
        catch (SqliteException) { return null; }
    }

    public SqliteCommand Command(string sql, params (string Name, object? Value)[] args)
    {
        var c = _conn.CreateCommand();
        c.CommandText = sql;
        foreach (var (n, v) in args) c.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return c;
    }

    public void Dispose() => _conn.Dispose();
}
