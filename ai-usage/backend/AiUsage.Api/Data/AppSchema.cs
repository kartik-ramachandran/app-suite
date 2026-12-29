using Microsoft.EntityFrameworkCore;

namespace AiUsage.Api.Data;

/// <summary>The app's own table, raw SQL with IF NOT EXISTS: prices the user set for their models.</summary>
public static class AppSchema
{
    private static readonly string[] Statements =
    {
        @"CREATE TABLE IF NOT EXISTS ""ModelPriceOverrides"" (""Id"" INTEGER PRIMARY KEY AUTOINCREMENT, ""UserId"" TEXT NOT NULL, ""Model"" TEXT NOT NULL, ""InputPerMillion"" REAL NOT NULL, ""OutputPerMillion"" REAL NOT NULL, ""Notes"" TEXT, ""CreatedAt"" TEXT, ""UpdatedAt"" TEXT)",
        @"CREATE INDEX IF NOT EXISTS ""IX_ModelPriceOverrides_UserId"" ON ""ModelPriceOverrides"" (""UserId"")",
    };

    public static async Task EnsureAsync(AppDbContext db, CancellationToken ct = default)
    {
        foreach (var sql in Statements) await db.Database.ExecuteSqlRawAsync(sql, ct);
    }
}
