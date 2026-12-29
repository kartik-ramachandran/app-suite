using Microsoft.EntityFrameworkCore;

namespace ContractExplainer.Api.Data;

/// <summary>
/// The app's raw-SQL tables, created on start with IF NOT EXISTS. Every statement
/// is idempotent and is never changed in a way that is unsafe for a database that
/// already ran it; new columns are added with <see cref="Column"/>.
/// </summary>
public static class AppSchema
{
    private static string Pk(bool sqlite) => sqlite ? "INTEGER PRIMARY KEY AUTOINCREMENT" : "SERIAL PRIMARY KEY";

    public static async Task EnsureAsync(AppDbContext db, ILogger logger)
    {
        var sqlite = db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite";
        foreach (var sql in Statements(sqlite))
        {
            try { await db.Database.ExecuteSqlRawAsync(sql); }
            catch (Exception ex) { logger.LogWarning(ex, "Schema step failed: {Sql}", sql.Length > 80 ? sql[..80] : sql); }
        }
    }

    public static IEnumerable<string> Statements(bool sqlite)
    {
        var pk = Pk(sqlite);
        foreach (var s in AppTables.Statements) yield return s.Replace("{PK}", pk);
        yield return Services.AtriumUpcoming.CreateTable.Replace("INTEGER PRIMARY KEY", sqlite ? "INTEGER PRIMARY KEY" : "SERIAL PRIMARY KEY");
        yield return Services.AtriumUpcoming.CreateIndex;
    }
}
