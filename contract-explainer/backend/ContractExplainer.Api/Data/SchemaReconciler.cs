using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Logging;

namespace ContractExplainer.Api.Data;

/// <summary>
/// Keeps an existing SQLite database in step with the EF model.
///
/// The app builds its database with EnsureCreated, which does nothing to a database
/// that already exists — so without this, any entity added or changed after a user's
/// first run fails with "no such table" / "no such column". Run it straight after
/// EnsureCreated: it compares the model with the database and
///   • creates every table the model has and the database doesn't (with its indexes),
///   • adds every column a table is missing (NOT NULL columns get a default: the
///     model's default if it has one, otherwise the type's zero value / ''),
///   • creates missing indexes on existing tables.
/// It never drops, renames or alters anything that is already there. Each statement
/// runs on its own: a failure is logged as a warning and the rest still run.
/// Idempotent — a database that already matches makes 0 changes. Not SQLite → no-op.
///
/// The SQL comes from EF's own migrations pipeline (model differ + SQLite SQL
/// generator) run against an empty source model, so table, type and constraint
/// definitions are exactly what EnsureCreated would have produced; table splitting,
/// owned types and TPH discriminators are handled by EF's relational model.
/// </summary>
public static class SchemaReconciler
{
    public static async Task<int> ReconcileAsync(DbContext db, ILogger logger, CancellationToken ct = default)
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.Sqlite") return 0;

        var model = db.GetService<IDesignTimeModel>().Model;
        var differ = db.GetService<IMigrationsModelDiffer>();
        var sqlGenerator = db.GetService<IMigrationsSqlGenerator>();

        // Everything EnsureCreated would create on an empty database.
        var operations = differ.GetDifferences(null, model.GetRelationalModel());

        var conn = db.Database.GetDbConnection();
        var opened = false;
        if (conn.State != ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(ct);
            opened = true;
        }

        var changes = 0;
        try
        {
            var tables = await NamesAsync(conn, "SELECT name FROM sqlite_master WHERE type = 'table'", ct);
            var indexes = await NamesAsync(conn, "SELECT name FROM sqlite_master WHERE type = 'index'", ct);
            var createdTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            async Task<bool> RunAsync(MigrationOperation op, string what)
            {
                try
                {
                    foreach (var command in sqlGenerator.Generate(new[] { op }, model))
                    {
                        await using var cmd = conn.CreateCommand();
                        cmd.CommandText = command.CommandText;
                        await cmd.ExecuteNonQueryAsync(ct);
                    }
                    logger.LogInformation("Schema: {What}", what);
                    changes++;
                    return true;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Schema: could not {What}: {Message}", what, ex.Message);
                    return false;
                }
            }

            // 1) Missing tables; 2) missing columns of existing tables.
            foreach (var create in operations.OfType<CreateTableOperation>())
            {
                if (!tables.Contains(create.Name))
                {
                    if (await RunAsync(create, $"created table {create.Name}"))
                        createdTables.Add(create.Name);
                    continue;
                }

                var existing = await NamesAsync(conn, $"SELECT name FROM pragma_table_info('{create.Name.Replace("'", "''")}')", ct);
                foreach (var column in create.Columns)
                {
                    if (existing.Contains(column.Name)) continue;
                    if (create.PrimaryKey?.Columns.Contains(column.Name) == true)
                    {
                        logger.LogWarning("Schema: table {Table} is missing primary-key column {Column}; SQLite can't add one — "
                            + "rebuild that table by hand.", create.Name, column.Name);
                        continue;
                    }
                    if (column.ComputedColumnSql != null)
                    {
                        logger.LogWarning("Schema: table {Table} is missing computed column {Column}; not added.", create.Name, column.Name);
                        continue;
                    }
                    var add = ToAddColumn(create.Name, column);
                    await RunAsync(add, $"added column {create.Name}.{column.Name} ({add.ColumnType ?? add.ClrType.Name}"
                        + (add.IsNullable ? " NULL" : $" NOT NULL DEFAULT {add.DefaultValueSql ?? Describe(add.DefaultValue)}") + ")");
                }
            }

            // 3) Missing indexes (new tables' and existing tables').
            foreach (var index in operations.OfType<CreateIndexOperation>())
            {
                if (indexes.Contains(index.Name)) continue;
                if (!tables.Contains(index.Table) && !createdTables.Contains(index.Table)) continue;   // table creation failed
                await RunAsync(index, $"created index {index.Name} on {index.Table}");
            }
        }
        finally
        {
            if (opened) await db.Database.CloseConnectionAsync();
        }

        if (changes > 0) logger.LogInformation("Schema: brought the database up to date with the model ({Changes} change(s)).", changes);
        return changes;
    }

    /// <summary>The column as an ALTER TABLE … ADD COLUMN; NOT NULL columns always get a default (SQLite needs one).</summary>
    private static AddColumnOperation ToAddColumn(string table, AddColumnOperation column)
    {
        var add = new AddColumnOperation
        {
            Table = table,
            Schema = column.Schema,
            Name = column.Name,
            ClrType = column.ClrType,
            ColumnType = column.ColumnType,
            IsUnicode = column.IsUnicode,
            IsFixedLength = column.IsFixedLength,
            MaxLength = column.MaxLength,
            Precision = column.Precision,
            Scale = column.Scale,
            IsRowVersion = column.IsRowVersion,
            IsNullable = column.IsNullable,
            DefaultValue = column.DefaultValue,
            DefaultValueSql = column.DefaultValueSql,
            Collation = column.Collation,
            Comment = column.Comment,
        };
        foreach (var annotation in column.GetAnnotations()) add[annotation.Name] = annotation.Value;

        if (!add.IsNullable && add.DefaultValue == null && add.DefaultValueSql == null)
            add.DefaultValue = ZeroValue(add.ClrType);
        if (!add.IsNullable && add.DefaultValue == null && add.DefaultValueSql == null)
            add.DefaultValueSql = "''";
        return add;
    }

    private static object? ZeroValue(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string)) return "";
        if (type == typeof(byte[])) return Array.Empty<byte>();
        if (type.IsEnum) return Enum.ToObject(type, 0);
        return type.IsValueType ? Activator.CreateInstance(type) : null;
    }

    private static string Describe(object? value) => value switch
    {
        null => "NULL",
        string s => $"'{s}'",
        byte[] b => $"x'{Convert.ToHexString(b)}'",
        DateTime d => $"'{d:yyyy-MM-dd HH:mm:ss}'",
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "",
    };

    private static async Task<HashSet<string>> NamesAsync(DbConnection conn, string sql, CancellationToken ct)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            if (!reader.IsDBNull(0)) names.Add(reader.GetString(0));
        return names;
    }
}
