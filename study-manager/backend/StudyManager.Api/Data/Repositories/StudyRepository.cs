using Microsoft.EntityFrameworkCore;

namespace StudyManager.Api.Data.Repositories;

public sealed record StudyDocRow(int Id, string StyleId, string? Topic, string? Title, string? CreatedAt);
public sealed record StudyDocFullRow(int Id, string StyleId, string? Topic, string? Title, string DataJson, string? CreatedAt);
public sealed record StudyReviewRow(int DocId, string StateJson, string? DueAt, string? Title, string? StyleId);
public sealed record InklingListRow(int Id, string? Title, string? UpdatedAt);
public sealed record InklingFullRow(int Id, string? Title, string ContentJson, string? UpdatedAt);

/// <summary>
/// The study tables (StudyDocs, StudyReviews, InklingDocs). They have no EF
/// entity (see SchemaStatements), so this is where their SQL lives. Every
/// statement is scoped by user id.
/// </summary>
public sealed class StudyRepository
{
    private const int MaxInklingDocs = 100;

    private readonly PromptDbContext _db;
    public StudyRepository(PromptDbContext db) => _db = db;

    private static string Now => DateTime.UtcNow.ToString("o");

    // ── Study documents ─────────────────────────────────────────────────────

    // RETURNING keeps insert + id atomic. ToListAsync, NOT FirstAsync: LINQ
    // operators compose a SELECT around the SQL, which is invalid for
    // INSERT…RETURNING and throws at runtime.
    public async Task<int> AddDocAsync(string userId, string styleId, string? topic, string title, string dataJson, CancellationToken ct = default) =>
        (await _db.Database.SqlQuery<int>($@"
            INSERT INTO ""StudyDocs"" (""UserId"", ""StyleId"", ""Topic"", ""Title"", ""DataJson"", ""CreatedAt"")
            VALUES ({userId}, {styleId}, {topic ?? ""}, {title}, {dataJson}, {Now})
            RETURNING ""Id"" AS ""Value""").ToListAsync(ct))[0];

    public async Task<HashSet<string>> GetTitlesAsync(string userId, CancellationToken ct = default) =>
        (await _db.Database.SqlQuery<string?>(
            $@"SELECT ""Title"" AS ""Value"" FROM ""StudyDocs"" WHERE ""UserId""={userId}").ToListAsync(ct))
        .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The latest 30.</summary>
    public Task<List<StudyDocRow>> GetDocsAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<StudyDocRow>($@"
            SELECT ""Id"", ""StyleId"", ""Topic"", ""Title"", ""CreatedAt""
            FROM ""StudyDocs"" WHERE ""UserId""={userId} ORDER BY ""Id"" DESC LIMIT 30").ToListAsync(ct);

    public async Task<StudyDocFullRow?> GetDocAsync(string userId, int id, CancellationToken ct = default) =>
        (await _db.Database.SqlQuery<StudyDocFullRow>($@"
            SELECT ""Id"", ""StyleId"", ""Topic"", ""Title"", ""DataJson"", ""CreatedAt""
            FROM ""StudyDocs"" WHERE ""Id""={id} AND ""UserId""={userId}").ToListAsync(ct)).FirstOrDefault();

    /// <summary>Deletes the document and its review state.</summary>
    public async Task DeleteDocAsync(string userId, int id, CancellationToken ct = default)
    {
        await _db.Database.ExecuteSqlAsync($@"DELETE FROM ""StudyDocs"" WHERE ""Id""={id} AND ""UserId""={userId}", ct);
        await _db.Database.ExecuteSqlAsync($@"DELETE FROM ""StudyReviews"" WHERE ""DocId""={id} AND ""UserId""={userId}", ct);
    }

    // ── Reviews (one row per user + document) ───────────────────────────────

    /// <summary>Review states with the document's title and style, soonest due first.</summary>
    public Task<List<StudyReviewRow>> GetReviewsAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<StudyReviewRow>($@"
            SELECT r.""DocId"", r.""StateJson"", r.""DueAt"", d.""Title"", d.""StyleId""
            FROM ""StudyReviews"" r
            JOIN ""StudyDocs"" d ON d.""Id"" = r.""DocId"" AND d.""UserId"" = r.""UserId""
            WHERE r.""UserId""={userId} ORDER BY r.""DueAt"" LIMIT 100").ToListAsync(ct);

    /// <summary>False when the document doesn't exist or isn't the user's.</summary>
    public async Task<bool> SaveReviewAsync(string userId, int docId, string stateJson, string? dueAt, string savedAt, CancellationToken ct = default)
    {
        var owns = await _db.Database.SqlQuery<int>($@"
            SELECT ""Id"" AS ""Value"" FROM ""StudyDocs"" WHERE ""Id""={docId} AND ""UserId""={userId}").ToListAsync(ct);
        if (owns.Count == 0) return false;

        await _db.Database.ExecuteSqlAsync($@"
            INSERT INTO ""StudyReviews"" (""UserId"", ""DocId"", ""StateJson"", ""DueAt"", ""UpdatedAt"")
            VALUES ({userId}, {docId}, {stateJson}, {dueAt}, {savedAt})
            ON CONFLICT (""UserId"", ""DocId"") DO UPDATE SET
                ""StateJson""=excluded.""StateJson"", ""DueAt""=excluded.""DueAt"", ""UpdatedAt""=excluded.""UpdatedAt""", ct);
        return true;
    }

    // ── Inkling documents ───────────────────────────────────────────────────

    /// <summary>Update <paramref name="id"/> if it is the user's, else insert; keeps the newest 100. Returns the id saved.</summary>
    public async Task<int> SaveInklingAsync(string userId, int? id, string title, string contentJson, string savedAt, CancellationToken ct = default)
    {
        if (id is int existing)
        {
            var updated = await _db.Database.ExecuteSqlAsync($@"
                UPDATE ""InklingDocs"" SET ""Title""={title}, ""ContentJson""={contentJson}, ""UpdatedAt""={savedAt}
                WHERE ""Id""={existing} AND ""UserId""={userId}", ct);
            if (updated > 0) return existing;
        }

        var newId = (await _db.Database.SqlQuery<int>($@"
            INSERT INTO ""InklingDocs"" (""UserId"", ""Title"", ""ContentJson"", ""CreatedAt"", ""UpdatedAt"")
            VALUES ({userId}, {title}, {contentJson}, {savedAt}, {savedAt})
            RETURNING ""Id"" AS ""Value""").ToListAsync(ct))[0];
        await _db.Database.ExecuteSqlAsync($@"
            DELETE FROM ""InklingDocs"" WHERE ""UserId""={userId} AND ""Id"" NOT IN (
                SELECT ""Id"" FROM ""InklingDocs"" WHERE ""UserId""={userId} ORDER BY ""Id"" DESC LIMIT {MaxInklingDocs})", ct);
        return newId;
    }

    public Task<List<InklingListRow>> GetInklingsAsync(string userId, CancellationToken ct = default) =>
        _db.Database.SqlQuery<InklingListRow>($@"
            SELECT ""Id"", ""Title"", ""UpdatedAt"" FROM ""InklingDocs""
            WHERE ""UserId""={userId} ORDER BY ""Id"" DESC LIMIT {MaxInklingDocs}").ToListAsync(ct);

    public async Task<InklingFullRow?> GetInklingAsync(string userId, int id, CancellationToken ct = default) =>
        (await _db.Database.SqlQuery<InklingFullRow>($@"
            SELECT ""Id"", ""Title"", ""ContentJson"", ""UpdatedAt"" FROM ""InklingDocs""
            WHERE ""Id""={id} AND ""UserId""={userId}").ToListAsync(ct)).FirstOrDefault();

    public Task DeleteInklingAsync(string userId, int id, CancellationToken ct = default) =>
        _db.Database.ExecuteSqlAsync($@"DELETE FROM ""InklingDocs"" WHERE ""Id""={id} AND ""UserId""={userId}", ct);
}
