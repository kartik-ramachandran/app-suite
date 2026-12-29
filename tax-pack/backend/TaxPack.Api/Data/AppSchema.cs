using Microsoft.EntityFrameworkCore;
using TaxPack.Api.Services;

namespace TaxPack.Api.Data;

/// <summary>The app's own tables, raw SQL with IF NOT EXISTS (only Users is an EF entity).</summary>
public static class AppSchema
{
    private static readonly string[] Statements =
    {
        @"CREATE TABLE IF NOT EXISTS ""TaxPackSettings"" (""Id"" INTEGER PRIMARY KEY AUTOINCREMENT, ""UserId"" TEXT NOT NULL, ""Preset"" TEXT, ""StartMonth"" INTEGER NOT NULL DEFAULT 4, ""StartDay"" INTEGER NOT NULL DEFAULT 1, ""CategoriesJson"" TEXT, ""MappingJson"" TEXT, ""UpdatedAt"" TEXT)",
        @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_TaxPackSettings_UserId"" ON ""TaxPackSettings"" (""UserId"")",
        @"CREATE TABLE IF NOT EXISTS ""TaxPackOverrides"" (""Id"" INTEGER PRIMARY KEY AUTOINCREMENT, ""UserId"" TEXT NOT NULL, ""SourceType"" TEXT NOT NULL, ""SourceId"" INTEGER NOT NULL, ""Category"" TEXT NOT NULL, ""UpdatedAt"" TEXT)",
        @"CREATE INDEX IF NOT EXISTS ""IX_TaxPackOverrides_UserId"" ON ""TaxPackOverrides"" (""UserId"", ""SourceType"", ""SourceId"")",
        @"CREATE TABLE IF NOT EXISTS ""TaxPackManualItems"" (""Id"" INTEGER PRIMARY KEY AUTOINCREMENT, ""UserId"" TEXT NOT NULL, ""Date"" TEXT NOT NULL, ""Merchant"" TEXT NOT NULL, ""Amount"" REAL NOT NULL, ""Currency"" TEXT, ""Category"" TEXT, ""Notes"" TEXT, ""CreatedAt"" TEXT, ""UpdatedAt"" TEXT)",
        @"CREATE INDEX IF NOT EXISTS ""IX_TaxPackManualItems_UserId"" ON ""TaxPackManualItems"" (""UserId"", ""Date"")",
        AiText.UsageTableSql,
    };

    public static async Task EnsureAsync(AppDbContext db, CancellationToken ct = default)
    {
        foreach (var sql in Statements) await db.Database.ExecuteSqlRawAsync(sql, ct);
    }
}
