using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using ContractExplainer.Api.Data;

namespace ContractExplainer.Api.Services;

/// <summary>One dated item for the other Atrium apps (Today reads them read-only).</summary>
public sealed record UpcomingItem(string Title, string? Detail, string Date, string Route);

/// <summary>
/// The suite's shared contract for dated items: a table AtriumUpcoming in this
/// app's own database (Id, Source, ItemId, Title, Detail, Date yyyy-MM-dd, Route,
/// UpdatedAt), rewritten for an item whenever that item changes. Other apps open
/// the database read-only and read it.
///
/// The table has no user column, so it is only filled where one person owns the
/// app: Atrium's local mode (or Atrium:ShareUpcoming=true). With sign-in on and
/// several accounts it stays empty, so one person's dates never reach another.
/// </summary>
public sealed class AtriumUpcoming
{
    public const string CreateTable = @"CREATE TABLE IF NOT EXISTS ""AtriumUpcoming"" (""Id"" INTEGER PRIMARY KEY, ""Source"" TEXT NOT NULL, ""ItemId"" TEXT NOT NULL, ""Title"" TEXT NOT NULL, ""Detail"" TEXT NULL, ""Date"" TEXT NOT NULL, ""Route"" TEXT NOT NULL, ""UpdatedAt"" TEXT NOT NULL)";
    public const string CreateIndex = @"CREATE INDEX IF NOT EXISTS ""IX_AtriumUpcoming_Item"" ON ""AtriumUpcoming"" (""Source"", ""ItemId"")";

    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    public AtriumUpcoming(AppDbContext db, IConfiguration config) { _db = db; _config = config; }

    public bool Enabled => _config.GetValue<bool?>("Atrium:ShareUpcoming") ?? _config.GetValue<bool>("LocalMode:Enabled");

    /// <summary>Replace every row of one item with <paramref name="items"/> (none = remove it).</summary>
    public async Task ReplaceAsync(string source, string itemId, IEnumerable<UpcomingItem> items, CancellationToken ct = default)
    {
        if (!Enabled) return;
        var now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""AtriumUpcoming"" WHERE ""Source""={source} AND ""ItemId""={itemId}", ct);
        foreach (var i in items)
            await _db.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO ""AtriumUpcoming"" (""Source"", ""ItemId"", ""Title"", ""Detail"", ""Date"", ""Route"", ""UpdatedAt"")
                VALUES ({source}, {itemId}, {i.Title}, {i.Detail}, {i.Date}, {i.Route}, {now})", ct);
        await tx.CommitAsync(ct);
    }
}
