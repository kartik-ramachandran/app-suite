namespace InteractionIntel.Api.Data;

/// <summary>
/// One step of the raw-SQL part of the schema. Every step must be idempotent:
/// <c>CREATE TABLE IF NOT EXISTS</c>, <c>CREATE INDEX IF NOT EXISTS</c>, a guarded
/// <c>DO</c> block, or an <see cref="AddColumnStep"/> (which checks the catalog
/// first, because SQLite has no <c>ADD COLUMN IF NOT EXISTS</c>).
/// </summary>
internal abstract record SchemaStep(string Name);

/// <summary>A statement run as-is. Executed through a plain DbCommand, so braces
/// (e.g. <c>DEFAULT '{}'</c>) are literal — EF's raw-SQL formatting used to turn
/// those into a FormatException that the old bootstrap swallowed.</summary>
internal sealed record SqlStep(string Name, string Sql) : SchemaStep(Name);

/// <summary>Run <paramref name="Sql"/> only if <paramref name="ConditionSql"/> returns a
/// non-zero count.</summary>
internal sealed record ConditionalStep(string Name, string ConditionSql, string Sql) : SchemaStep(Name);

/// <summary>Add a column if its table exists and the column does not. A missing
/// table is skipped (logged at debug) — these columns belong to tables created
/// by EF or by an earlier step.</summary>
internal sealed record AddColumnStep(string Table, string Column, string Definition)
    : SchemaStep($"add column {Table}.{Column}");

/// <summary>
/// The raw-SQL tables (no EF model) this app uses, filtered from the parent app's
/// SchemaStatements by tools/standalone/extract.py. Run once at startup by
/// <see cref="SchemaBootstrap"/>; every step is idempotent and nothing is dropped.
/// </summary>
internal static class SchemaStatements
{
    private const string SqlitePk = "INTEGER PRIMARY KEY AUTOINCREMENT";
    private const string PostgresPk = "SERIAL PRIMARY KEY";

    public static IReadOnlyList<SchemaStep> For(bool isSqlite)
    {
        var steps = new List<SchemaStep>();
        steps.AddRange(isSqlite ? SqliteOnly : PostgresOnly);
        var pk = isSqlite ? SqlitePk : PostgresPk;
        foreach (var step in Shared)
            steps.Add(step is SqlStep s ? s with { Sql = s.Sql.Replace("{PK}", pk) } : step);
        foreach (var (table, column, sqliteDef, postgresDef) in AddedColumns)
            steps.Add(new AddColumnStep(table, column, isSqlite ? sqliteDef : postgresDef ?? sqliteDef));
        return steps;
    }

    private static SqlStep Table(string name, string sql) => new($"table {name}", sql);
    private static SqlStep Index(string name, string sql) => new($"index {name}", sql);

    // ── SQLite ─────────────────────────────────────────────────────────────
    private static readonly SchemaStep[] SqliteOnly =
    {
    };

    // ── PostgreSQL ─────────────────────────────────────────────────────────
    private static readonly SchemaStep[] PostgresOnly =
    {
    };

    // ── Both providers: the tables that used to be created lazily ───────────
    // Dialect-neutral (TEXT/INTEGER/REAL only); {PK} is the auto-increment key.
    private static readonly SchemaStep[] Shared =
    {
        // Webhooks (was WebhooksController + WebhookDispatcher)
        Table("WebhookSubscriptions", @"CREATE TABLE IF NOT EXISTS ""WebhookSubscriptions"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Url"" TEXT NOT NULL, ""Secret"" TEXT NOT NULL, ""Modules"" TEXT, ""Active"" INTEGER NOT NULL DEFAULT 1, ""CreatedAt"" TEXT)"),
        Index("IX_WebhookSubscriptions_UserId", @"CREATE INDEX IF NOT EXISTS ""IX_WebhookSubscriptions_UserId"" ON ""WebhookSubscriptions"" (""UserId"")"),
    };

    // ── Columns added to tables after they first shipped ────────────────────
    // (table, column, SQLite definition, Postgres definition if different).
    // Most are EF-mapped and already present on any database built by a
    // migration; they stay for databases that predate those migrations.
    private static readonly (string Table, string Column, string Sqlite, string? Postgres)[] AddedColumns =
    {
    };
}
