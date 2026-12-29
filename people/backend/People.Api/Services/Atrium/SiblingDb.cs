using Microsoft.Data.Sqlite;

namespace People.Api.Services.Atrium;

/// <summary>Why a sibling app's data couldn't be read: the app isn't set up (yet), or it is but has no account for this person.</summary>
public enum SiblingState { Ok, NoApp, NoAccount }

/// <summary>
/// Another Atrium app's SQLite database, opened READ-ONLY. Nothing here ever
/// writes to it. A missing file, table or column means "that app isn't set up"
/// and is reported as such rather than thrown.
/// </summary>
public sealed class SiblingDb : IDisposable
{
    public string Slug { get; }
    public SqliteConnection Connection { get; }
    private readonly Dictionary<string, HashSet<string>?> _columns = new(StringComparer.OrdinalIgnoreCase);

    private SiblingDb(string slug, SqliteConnection conn) { Slug = slug; Connection = conn; }

    /// <summary>The sibling's database, or null when there is no such file (the app hasn't been set up here).</summary>
    public static SiblingDb? Open(string slug)
    {
        var path = AtriumApps.DatabasePath(slug);
        if (path is null || !File.Exists(path) || new FileInfo(path).Length == 0) return null;
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 5,
        }.ToString();
        var conn = new SqliteConnection(cs);
        try { conn.Open(); }
        catch { conn.Dispose(); throw; }
        return new SiblingDb(slug, conn);
    }

    /// <summary>The columns of a table, or null when there is no such table.</summary>
    public HashSet<string>? Columns(string table)
    {
        if (_columns.TryGetValue(table, out var known)) return known;
        using var cmd = Connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM pragma_table_info($t)";
        cmd.Parameters.AddWithValue("$t", table);
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var r = cmd.ExecuteReader())
            while (r.Read()) cols.Add(r.GetString(0));
        var result = cols.Count == 0 ? null : cols;
        _columns[table] = result;
        return result;
    }

    /// <summary>True when the table exists and has every one of <paramref name="columns"/>.</summary>
    public bool Has(string table, params string[] columns) =>
        Columns(table) is { } cols && columns.All(cols.Contains);

    /// <summary>
    /// The sibling's id for the signed-in person. Each app has its own accounts;
    /// they are matched by email (in local mode every app's single owner is
    /// owner@local.invalid). Null when the app has no account for them.
    /// </summary>
    public string? UserIdFor(string email)
    {
        if (!Has("Users", "Id", "Email")) return null;
        using var cmd = Connection.CreateCommand();
        cmd.CommandText = "SELECT CAST(Id AS TEXT) FROM Users WHERE lower(Email) = lower($e) LIMIT 1";
        cmd.Parameters.AddWithValue("$e", email);
        return cmd.ExecuteScalar() as string;
    }

    public SqliteCommand Command(string sql, params (string Name, object? Value)[] args)
    {
        var cmd = Connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    public void Dispose() => Connection.Dispose();

    /// <summary>A column's value as text, or null.</summary>
    public static string? Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture);
}
