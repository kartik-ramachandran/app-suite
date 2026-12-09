using Microsoft.EntityFrameworkCore;

namespace InteractionIntel.Api.Data;

/// <summary>
/// Raw-SQL tables (no EF model) this app reads and writes, copied from the
/// parent app's ApplyNonEfTablesAsync and filtered to the tables this app's
/// code actually references. Idempotent: every statement is IF NOT EXISTS.
/// </summary>
public static class SchemaBootstrap
{
    private static readonly string[] SqliteCmds = new string[]
    {
            "CREATE TABLE IF NOT EXISTS ModuleJobs (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, Module TEXT NOT NULL DEFAULT '', JobType TEXT NOT NULL DEFAULT '', Title TEXT NOT NULL DEFAULT '', Status TEXT NOT NULL DEFAULT 'running', ResultText TEXT, ErrorMessage TEXT, IsRead INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL DEFAULT (datetime('now')), CompletedAt TEXT, DurationMs INTEGER NOT NULL DEFAULT 0)",
            "CREATE INDEX IF NOT EXISTS IX_ModuleJobs_UserId_CreatedAt ON ModuleJobs (UserId, CreatedAt)",
            "CREATE TABLE IF NOT EXISTS InteractionSessions (Id TEXT PRIMARY KEY, UserId TEXT NOT NULL, SourceLabel TEXT NOT NULL DEFAULT '', Transcript TEXT NOT NULL DEFAULT '', AnalysesJson TEXT NOT NULL DEFAULT '', Intent TEXT, CreatedAt TEXT NOT NULL DEFAULT (datetime('now')), UpdatedAt TEXT NOT NULL DEFAULT (datetime('now')))",
            "ALTER TABLE InteractionSessions ADD COLUMN Intent TEXT",
            "CREATE TABLE IF NOT EXISTS Recordings (Id TEXT PRIMARY KEY, UserId TEXT NOT NULL, Title TEXT NOT NULL DEFAULT '', Notes TEXT, Kind TEXT NOT NULL DEFAULT 'video', Source TEXT NOT NULL DEFAULT 'upload', FileName TEXT NOT NULL DEFAULT '', ContentType TEXT NOT NULL DEFAULT '', SizeBytes INTEGER NOT NULL DEFAULT 0, DurationSeconds REAL NOT NULL DEFAULT 0, Width INTEGER NOT NULL DEFAULT 0, Height INTEGER NOT NULL DEFAULT 0, PosterFileName TEXT, TrimStart REAL, TrimEnd REAL, TranscriptStatus TEXT NOT NULL DEFAULT 'none', TranscriptError TEXT, TranscriptEngine TEXT, SegmentsJson TEXT NOT NULL DEFAULT '[]', InsightsJson TEXT NOT NULL DEFAULT '{}', CommentsJson TEXT NOT NULL DEFAULT '[]', Views INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL DEFAULT (datetime('now')), UpdatedAt TEXT NOT NULL DEFAULT (datetime('now')))",
            "CREATE INDEX IF NOT EXISTS IX_Recordings_UserId_CreatedAt ON Recordings (UserId, CreatedAt)",
            "CREATE INDEX IF NOT EXISTS IX_InteractionSessions_UserId ON InteractionSessions (UserId, Id)"
    };

    private static readonly string[] PostgresCmds = new string[]
    {
            @"CREATE TABLE IF NOT EXISTS ""ModuleJobs"" (""Id"" SERIAL PRIMARY KEY, ""UserId"" TEXT NOT NULL, ""Module"" TEXT NOT NULL DEFAULT '', ""JobType"" TEXT NOT NULL DEFAULT '', ""Title"" TEXT NOT NULL DEFAULT '', ""Status"" TEXT NOT NULL DEFAULT 'running', ""ResultText"" TEXT, ""ErrorMessage"" TEXT, ""IsRead"" BOOLEAN NOT NULL DEFAULT FALSE, ""CreatedAt"" TIMESTAMPTZ NOT NULL DEFAULT NOW(), ""CompletedAt"" TIMESTAMPTZ, ""DurationMs"" BIGINT NOT NULL DEFAULT 0)",
            @"CREATE INDEX IF NOT EXISTS ""IX_ModuleJobs_UserId_CreatedAt"" ON ""ModuleJobs"" (""UserId"", ""CreatedAt"")",
            @"CREATE TABLE IF NOT EXISTS ""InteractionSessions"" (""Id"" TEXT PRIMARY KEY, ""UserId"" TEXT NOT NULL, ""SourceLabel"" TEXT NOT NULL DEFAULT '', ""Transcript"" TEXT NOT NULL DEFAULT '', ""AnalysesJson"" TEXT NOT NULL DEFAULT '', ""Intent"" TEXT, ""CreatedAt"" TIMESTAMPTZ NOT NULL DEFAULT NOW(), ""UpdatedAt"" TIMESTAMPTZ NOT NULL DEFAULT NOW())",
            @"ALTER TABLE ""InteractionSessions"" ADD COLUMN IF NOT EXISTS ""Intent"" TEXT",
            @"CREATE TABLE IF NOT EXISTS ""Recordings"" (""Id"" TEXT PRIMARY KEY, ""UserId"" TEXT NOT NULL, ""Title"" TEXT NOT NULL DEFAULT '', ""Notes"" TEXT, ""Kind"" TEXT NOT NULL DEFAULT 'video', ""Source"" TEXT NOT NULL DEFAULT 'upload', ""FileName"" TEXT NOT NULL DEFAULT '', ""ContentType"" TEXT NOT NULL DEFAULT '', ""SizeBytes"" BIGINT NOT NULL DEFAULT 0, ""DurationSeconds"" DOUBLE PRECISION NOT NULL DEFAULT 0, ""Width"" INTEGER NOT NULL DEFAULT 0, ""Height"" INTEGER NOT NULL DEFAULT 0, ""PosterFileName"" TEXT, ""TrimStart"" DOUBLE PRECISION, ""TrimEnd"" DOUBLE PRECISION, ""TranscriptStatus"" TEXT NOT NULL DEFAULT 'none', ""TranscriptError"" TEXT, ""TranscriptEngine"" TEXT, ""SegmentsJson"" TEXT NOT NULL DEFAULT '[]', ""InsightsJson"" TEXT NOT NULL DEFAULT '{}', ""CommentsJson"" TEXT NOT NULL DEFAULT '[]', ""Views"" INTEGER NOT NULL DEFAULT 0, ""CreatedAt"" TIMESTAMPTZ NOT NULL DEFAULT NOW(), ""UpdatedAt"" TIMESTAMPTZ NOT NULL DEFAULT NOW())",
            @"CREATE INDEX IF NOT EXISTS ""IX_Recordings_UserId_CreatedAt"" ON ""Recordings"" (""UserId"", ""CreatedAt"")",
            @"CREATE INDEX IF NOT EXISTS ""IX_InteractionSessions_UserId"" ON ""InteractionSessions"" (""UserId"", ""Id"")"
    };

    public static async Task ApplyAsync(PromptDbContext context, ILogger logger)
    {
        var isSqlite = context.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) ?? true;
        foreach (var cmd in isSqlite ? SqliteCmds : PostgresCmds)
        {
            // Raw SQL is run through string.Format, so a literal {} default (JSON) must be doubled.
            try { await context.Database.ExecuteSqlRawAsync(cmd.Replace("{", "{{").Replace("}", "}}")); }
            catch (Exception ex) { logger.LogWarning(ex, "Schema bootstrap statement failed: {Cmd}", cmd.Length > 80 ? cmd[..80] : cmd); }
        }
    }
}
