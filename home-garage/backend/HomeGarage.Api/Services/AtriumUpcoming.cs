using Microsoft.EntityFrameworkCore;
using HomeGarage.Api.Data;

namespace HomeGarage.Api.Services;

/// <summary>One dated thing, as other Atrium apps (Today) read it.</summary>
/// <param name="ItemId">Unique within this app, e.g. "vehicle:3:registration".</param>
/// <param name="Date">yyyy-MM-dd.</param>
/// <param name="Route">Where to open it in this app, e.g. "/?vehicle=3".</param>
public sealed record UpcomingRow(string ItemId, string Title, string? Detail, string Date, string Route);

/// <summary>
/// The suite's shared contract for dated items. Each app with due dates keeps a
/// table AtriumUpcoming in its own database:
///   Id INTEGER PRIMARY KEY, Source TEXT, ItemId TEXT, Title TEXT, Detail TEXT NULL,
///   Date TEXT (yyyy-MM-dd), Route TEXT, UpdatedAt TEXT
/// plus UserId (the owner, for apps used by more than one account). Other apps
/// open this database read-only and read it; this app rewrites an item's rows
/// whenever the item changes, and re-checks everything at start-up and every few
/// hours (some dates move with the calendar).
/// </summary>
public static class AtriumUpcoming
{
    public static IEnumerable<string> Schema()
    {
        yield return @"CREATE TABLE IF NOT EXISTS ""AtriumUpcoming"" (""Id"" INTEGER PRIMARY KEY AUTOINCREMENT, ""Source"" TEXT NOT NULL,
            ""ItemId"" TEXT NOT NULL, ""Title"" TEXT NOT NULL, ""Detail"" TEXT NULL, ""Date"" TEXT NOT NULL, ""Route"" TEXT NOT NULL,
            ""UpdatedAt"" TEXT NOT NULL, ""UserId"" TEXT NULL)";
        yield return @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_AtriumUpcoming_Source_ItemId"" ON ""AtriumUpcoming"" (""Source"", ""ItemId"")";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_AtriumUpcoming_Date"" ON ""AtriumUpcoming"" (""Date"")";
    }

    /// <summary>
    /// Replace every row of one item (<paramref name="itemPrefix"/> and anything
    /// under "<paramref name="itemPrefix"/>:") with <paramref name="rows"/>.
    /// </summary>
    public static async Task ReplaceAsync(AppDbContext db, string source, string userId, string itemPrefix, IEnumerable<UpcomingRow> rows, CancellationToken ct = default)
    {
        var like = itemPrefix + ":%";
        var now = DateTime.UtcNow.ToString("o");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            DELETE FROM ""AtriumUpcoming"" WHERE ""Source""={source} AND (""ItemId""={itemPrefix} OR ""ItemId"" LIKE {like})", ct);
        foreach (var r in rows)
            await db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO ""AtriumUpcoming"" (""Source"", ""ItemId"", ""Title"", ""Detail"", ""Date"", ""Route"", ""UpdatedAt"", ""UserId"")
                VALUES ({source}, {r.ItemId}, {r.Title}, {r.Detail}, {r.Date}, {r.Route}, {now}, {userId})", ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Replace all of one user's rows (the periodic re-check).</summary>
    public static async Task ReplaceAllAsync(AppDbContext db, string source, string userId, IEnumerable<UpcomingRow> rows, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow.ToString("o");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""AtriumUpcoming"" WHERE ""Source""={source} AND ""UserId""={userId}", ct);
        foreach (var r in rows)
            await db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO ""AtriumUpcoming"" (""Source"", ""ItemId"", ""Title"", ""Detail"", ""Date"", ""Route"", ""UpdatedAt"", ""UserId"")
                VALUES ({source}, {r.ItemId}, {r.Title}, {r.Detail}, {r.Date}, {r.Route}, {now}, {userId})", ct);
        await tx.CommitAsync(ct);
    }
}

/// <summary>Re-checks every user's upcoming rows at start-up and every six hours.</summary>
public sealed class UpcomingRefresher : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<UpcomingRefresher> _logger;
    public UpcomingRefresher(IServiceScopeFactory scopes, ILogger<UpcomingRefresher> logger) { _scopes = scopes; _logger = logger; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        do
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var sync = scope.ServiceProvider.GetRequiredService<IUpcomingWriter>();
                foreach (var userId in await db.Users.Select(u => u.Id).ToListAsync(stoppingToken))
                    await sync.RefreshAllAsync(userId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { _logger.LogWarning(ex, "Couldn't refresh the upcoming list"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>The app's own writer for its AtriumUpcoming rows.</summary>
public interface IUpcomingWriter
{
    Task RefreshAllAsync(string userId, CancellationToken ct = default);
}
