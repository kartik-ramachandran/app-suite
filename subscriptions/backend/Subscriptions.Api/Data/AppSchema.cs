using Microsoft.EntityFrameworkCore;
using Subscriptions.Api.Features;
using Subscriptions.Api.Services;

namespace Subscriptions.Api.Data;

/// <summary>
/// The app's own tables, raw SQL with IF NOT EXISTS (only Users is an EF entity),
/// so a fresh or wiped database heals itself on start.
/// </summary>
public static class AppSchema
{
    private static readonly string[] Statements =
    {
        @"CREATE TABLE IF NOT EXISTS ""Subscriptions"" (""Id"" INTEGER PRIMARY KEY AUTOINCREMENT, ""UserId"" TEXT NOT NULL, ""Name"" TEXT NOT NULL, ""MerchantKey"" TEXT, ""Category"" TEXT, ""Cadence"" TEXT NOT NULL, ""Amount"" REAL, ""Currency"" TEXT, ""Status"" TEXT NOT NULL DEFAULT 'active', ""FirstSeen"" TEXT, ""LastSeen"" TEXT, ""NextExpected"" TEXT, ""AmountVaries"" INTEGER NOT NULL DEFAULT 0, ""ReviewedAt"" TEXT, ""RemindAfter"" TEXT, ""ReviewDecision"" TEXT, ""Notes"" TEXT, ""CreatedAt"" TEXT, ""UpdatedAt"" TEXT)",
        @"CREATE INDEX IF NOT EXISTS ""IX_Subscriptions_UserId"" ON ""Subscriptions"" (""UserId"", ""MerchantKey"")",
        @"CREATE TABLE IF NOT EXISTS ""SubscriptionCharges"" (""Id"" INTEGER PRIMARY KEY AUTOINCREMENT, ""UserId"" TEXT NOT NULL, ""SubscriptionId"" INTEGER NOT NULL, ""ChargeDate"" TEXT NOT NULL, ""Amount"" REAL NOT NULL, ""Currency"" TEXT, ""CreatedAt"" TEXT)",
        @"CREATE INDEX IF NOT EXISTS ""IX_SubscriptionCharges_UserId"" ON ""SubscriptionCharges"" (""UserId"", ""SubscriptionId"", ""ChargeDate"")",
        UpcomingWriter.TableSql,
        AiText.UsageTableSql,
    };

    public static async Task EnsureAsync(AppDbContext db, CancellationToken ct = default)
    {
        foreach (var sql in Statements) await db.Database.ExecuteSqlRawAsync(sql, ct);
        // Dates move on: refresh the shared upcoming list on every start.
        await UpcomingWriter.SyncAllAsync(db, ct);
    }
}
