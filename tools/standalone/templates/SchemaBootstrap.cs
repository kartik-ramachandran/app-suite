using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
//#PG using Npgsql;

namespace __NS__.Data;

/// <summary>
/// Runs <see cref="SchemaStatements"/> (the raw-SQL tables this app uses, no EF
/// model) once at startup, after EnsureCreated and SchemaReconciler. The same
/// runner as the parent app's DatabaseInitializer: every step is idempotent,
/// "already exists" is skipped, and any other failure stops startup instead of
/// surfacing later as a missing table.
/// </summary>
public static class SchemaBootstrap
{
    private static readonly Regex Identifier = new("^[A-Za-z0-9_]+$", RegexOptions.Compiled);

    public static async Task ApplyAsync(PromptDbContext db, ILogger logger, CancellationToken ct = default)
    {
        var isSqlite = db.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) ?? true;
        var conn = db.Database.GetDbConnection();
        var opened = conn.State != ConnectionState.Open;
        if (opened) await db.Database.OpenConnectionAsync(ct);
        try
        {
            foreach (var step in SchemaStatements.For(isSqlite))
            {
                try
                {
                    switch (step)
                    {
                        case SqlStep s:
                            await ExecuteAsync(conn, s.Sql, ct);
                            break;
                        case ConditionalStep c:
                            if (await CountAsync(conn, c.ConditionSql, ct) > 0) await ExecuteAsync(conn, c.Sql, ct);
                            break;
                        case AddColumnStep a:
                            await AddColumnIfMissingAsync(conn, a, isSqlite, logger, ct);
                            break;
                        default:
                            throw new InvalidOperationException($"Unknown schema step type {step.GetType().Name}");
                    }
                }
                catch (Exception ex) when (IsAlreadyExists(ex))
                {
                    logger.LogDebug("Schema step {Step}: already present", step.Name);
                }
                catch (DbException ex)
                {
                    logger.LogCritical(ex, "Schema step {Step} failed: {Message}", step.Name, ex.Message);
                    throw new InvalidOperationException($"Database initialisation failed at step '{step.Name}': {ex.Message}", ex);
                }
            }
        }
        finally
        {
            if (opened) await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task AddColumnIfMissingAsync(DbConnection conn, AddColumnStep a, bool isSqlite, ILogger logger, CancellationToken ct)
    {
        // Identifiers are literals in SchemaStatements, never request data, and are still checked.
        if (!Identifier.IsMatch(a.Table) || !Identifier.IsMatch(a.Column))
            throw new InvalidOperationException($"Refusing schema step with unexpected identifier: {a.Name}");

        var table = isSqlite
            ? $"SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '{a.Table}'"
            : $"SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = '{a.Table}'";
        var column = isSqlite
            ? $"SELECT COUNT(*) FROM pragma_table_info('{a.Table}') WHERE name = '{a.Column}'"
            : $"SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = '{a.Table}' AND column_name = '{a.Column}'";
        if (await CountAsync(conn, table, ct) == 0 || await CountAsync(conn, column, ct) > 0) return;

        await ExecuteAsync(conn, $"ALTER TABLE \"{a.Table}\" ADD COLUMN \"{a.Column}\" {a.Definition}", ct);
        logger.LogInformation("Schema: added column {Table}.{Column}", a.Table, a.Column);
    }

    /// <summary>The only errors that mean "this step was already applied".</summary>
    private static bool IsAlreadyExists(Exception ex) => ex switch
    {
        //#PG PostgresException pg => pg.SqlState is PostgresErrorCodes.DuplicateTable
        //#PG     or PostgresErrorCodes.DuplicateColumn or PostgresErrorCodes.DuplicateObject,
        SqliteException sq => sq.SqliteErrorCode == 1
            && (sq.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase)
                || sq.Message.Contains("duplicate column name", StringComparison.OrdinalIgnoreCase)),
        _ => false,
    };

    private static async Task ExecuteAsync(DbConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<long> CountAsync(DbConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var result = await cmd.ExecuteScalarAsync(ct);
        return result is null or DBNull ? 0 : Convert.ToInt64(result);
    }
}
