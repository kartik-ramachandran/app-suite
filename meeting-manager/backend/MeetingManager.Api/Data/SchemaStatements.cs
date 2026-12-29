namespace MeetingManager.Api.Data;

/// <summary>
/// One step of the raw-SQL part of the schema. Every step must be idempotent:
/// <c>CREATE TABLE IF NOT EXISTS</c>, <c>CREATE INDEX IF NOT EXISTS</c>, a guarded
/// <c>DO</c> block, or an <see cref="AddColumnStep"/> (which checks the catalog
/// first, because SQLite has no <c>ADD COLUMN IF NOT EXISTS</c>).
/// </summary>
internal abstract record SchemaStep(string Name);

/// <summary>A statement run as-is. Executed through a plain DbCommand, so braces
/// (e.g. <c>DEFAULT '{}'</c>) are literal — EF's raw-SQL formatting used to turn
/// those into a FormatException that the old bootstrap swallowed.</summary>
internal sealed record SqlStep(string Name, string Sql) : SchemaStep(Name);

/// <summary>Run <paramref name="Sql"/> only if <paramref name="ConditionSql"/> returns a
/// non-zero count.</summary>
internal sealed record ConditionalStep(string Name, string ConditionSql, string Sql) : SchemaStep(Name);

/// <summary>Add a column if its table exists and the column does not. A missing
/// table is skipped (logged at debug) — these columns belong to tables created
/// by EF or by an earlier step.</summary>
internal sealed record AddColumnStep(string Table, string Column, string Definition)
    : SchemaStep($"add column {Table}.{Column}");

/// <summary>
/// The raw-SQL tables (no EF model) this app uses, filtered from the parent app's
/// SchemaStatements by tools/standalone/extract.py. Run once at startup by
/// <see cref="SchemaBootstrap"/>; every step is idempotent and nothing is dropped.
/// </summary>
internal static class SchemaStatements
{
    private const string SqlitePk = "INTEGER PRIMARY KEY AUTOINCREMENT";
    private const string PostgresPk = "SERIAL PRIMARY KEY";

    public static IReadOnlyList<SchemaStep> For(bool isSqlite)
    {
        var steps = new List<SchemaStep>();
        steps.AddRange(isSqlite ? SqliteOnly : PostgresOnly);
        var pk = isSqlite ? SqlitePk : PostgresPk;
        foreach (var step in Shared)
            steps.Add(step is SqlStep s ? s with { Sql = s.Sql.Replace("{PK}", pk) } : step);
        foreach (var (table, column, sqliteDef, postgresDef) in AddedColumns)
            steps.Add(new AddColumnStep(table, column, isSqlite ? sqliteDef : postgresDef ?? sqliteDef));
        return steps;
    }

    private static SqlStep Table(string name, string sql) => new($"table {name}", sql);
    private static SqlStep Index(string name, string sql) => new($"index {name}", sql);

    // ── SQLite ─────────────────────────────────────────────────────────────
    private static readonly SchemaStep[] SqliteOnly =
    {
        Table("CalendarConnections", "CREATE TABLE IF NOT EXISTS CalendarConnections (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, Provider TEXT NOT NULL, AccessToken TEXT NOT NULL DEFAULT '', RefreshToken TEXT NOT NULL DEFAULT '', TokenExpiresAt TEXT NOT NULL DEFAULT '', CalendarEmail TEXT NOT NULL DEFAULT '', DisplayName TEXT NOT NULL DEFAULT '', IsActive INTEGER NOT NULL DEFAULT 1, CreatedAt TEXT NOT NULL DEFAULT (datetime('now')), UpdatedAt TEXT NOT NULL DEFAULT (datetime('now')))"),
        Index("IX_CalendarConnections_UserId", "CREATE INDEX IF NOT EXISTS IX_CalendarConnections_UserId ON CalendarConnections (UserId)"),
        Table("CalendarEvents", "CREATE TABLE IF NOT EXISTS CalendarEvents (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, CalendarConnectionId INTEGER NOT NULL, Provider TEXT NOT NULL, ProviderEventId TEXT NOT NULL, Title TEXT NOT NULL DEFAULT '', Description TEXT, Location TEXT, MeetingLink TEXT, StartDateTime TEXT NOT NULL, EndDateTime TEXT NOT NULL, Timezone TEXT NOT NULL DEFAULT 'UTC', OrganizerEmail TEXT, OrganizerName TEXT, BusyStatus TEXT NOT NULL DEFAULT 'busy', IsAllDay INTEGER NOT NULL DEFAULT 0, IsRecurring INTEGER NOT NULL DEFAULT 0, AttendeesJson TEXT NOT NULL DEFAULT '[]', RawPayloadJson TEXT, LastSyncedAt TEXT NOT NULL DEFAULT (datetime('now')))"),
        Index("IX_CalendarEvents_UserId_Start", "CREATE INDEX IF NOT EXISTS IX_CalendarEvents_UserId_Start ON CalendarEvents (UserId, StartDateTime)"),
        Index("IX_CalendarEvents_Provider_EventId", "CREATE UNIQUE INDEX IF NOT EXISTS IX_CalendarEvents_Provider_EventId ON CalendarEvents (CalendarConnectionId, ProviderEventId)"),
        Table("MeetingWorkspaces", "CREATE TABLE IF NOT EXISTS MeetingWorkspaces (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, CalendarEventId INTEGER, ProviderEventId TEXT, EventTitle TEXT NOT NULL DEFAULT '', EventStart TEXT, EventEnd TEXT, AttendeesJson TEXT NOT NULL DEFAULT '[]', Objective TEXT, PrepPackJson TEXT, Notes TEXT, Summary TEXT, DecisionsJson TEXT NOT NULL DEFAULT '[]', RisksJson TEXT NOT NULL DEFAULT '[]', FollowUpDraft TEXT, ActionsJson TEXT NOT NULL DEFAULT '[]', CreatedAt TEXT NOT NULL DEFAULT (datetime('now')), UpdatedAt TEXT NOT NULL DEFAULT (datetime('now')))"),
        Index("IX_MeetingWorkspaces_UserId", "CREATE INDEX IF NOT EXISTS IX_MeetingWorkspaces_UserId ON MeetingWorkspaces (UserId)"),
        Table("MeetingTasks", "CREATE TABLE IF NOT EXISTS MeetingTasks (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, WorkspaceId INTEGER, Title TEXT NOT NULL, Description TEXT, Status TEXT NOT NULL DEFAULT 'open', Priority TEXT NOT NULL DEFAULT 'medium', DueDate TEXT, Owner TEXT, Source TEXT NOT NULL DEFAULT 'manual', CreatedAt TEXT NOT NULL DEFAULT (datetime('now')), UpdatedAt TEXT NOT NULL DEFAULT (datetime('now')))"),
        Index("IX_MeetingTasks_UserId", "CREATE INDEX IF NOT EXISTS IX_MeetingTasks_UserId ON MeetingTasks (UserId)"),
        Table("MeetingFollowUps", "CREATE TABLE IF NOT EXISTS MeetingFollowUps (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, WorkspaceId INTEGER, Title TEXT NOT NULL, Details TEXT, Owner TEXT, DueDate TEXT, Status TEXT NOT NULL DEFAULT 'pending', FollowUpType TEXT NOT NULL DEFAULT 'action', CreatedAt TEXT NOT NULL DEFAULT (datetime('now')), UpdatedAt TEXT NOT NULL DEFAULT (datetime('now')))"),
        Index("IX_MeetingFollowUps_UserId", "CREATE INDEX IF NOT EXISTS IX_MeetingFollowUps_UserId ON MeetingFollowUps (UserId)"),
        Table("UserTravelPrefs", "CREATE TABLE IF NOT EXISTS UserTravelPrefs (UserId TEXT PRIMARY KEY, DietaryPreferences TEXT, CreatedAt TEXT NOT NULL DEFAULT (datetime('now')), UpdatedAt TEXT NOT NULL DEFAULT (datetime('now')))"),
        Table("TravelGuides", "CREATE TABLE IF NOT EXISTS TravelGuides (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, Destination TEXT NOT NULL DEFAULT '', StartDate TEXT, EndDate TEXT, GuideJson TEXT NOT NULL DEFAULT '{}', CreatedAt TEXT NOT NULL DEFAULT (datetime('now')))"),
        Index("IX_TravelGuides_UserId", "CREATE INDEX IF NOT EXISTS IX_TravelGuides_UserId ON TravelGuides (UserId, Id)"),
    };

    // ── PostgreSQL ─────────────────────────────────────────────────────────
    private static readonly SchemaStep[] PostgresOnly =
    {
    };

    // ── Both providers: the tables that used to be created lazily ───────────
    // Dialect-neutral (TEXT/INTEGER/REAL only); {PK} is the auto-increment key.
    private static readonly SchemaStep[] Shared =
    {
        // Lifestyle snap-tools (were LifestyleTables.Ensure*Async)
        Table("Bills", @"CREATE TABLE IF NOT EXISTS ""Bills"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Biller"" TEXT, ""Category"" TEXT, ""Amount"" REAL, ""Currency"" TEXT, ""DueDate"" TEXT, ""Recurring"" TEXT, ""Notes"" TEXT, ""CreatedAt"" TEXT)"),
        Index("IX_Bills_UserId", @"CREATE INDEX IF NOT EXISTS ""IX_Bills_UserId"" ON ""Bills"" (""UserId"", ""DueDate"")"),
        Table("Warranties", @"CREATE TABLE IF NOT EXISTS ""Warranties"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Product"" TEXT, ""Brand"" TEXT, ""Retailer"" TEXT, ""PurchaseDate"" TEXT, ""WarrantyMonths"" INTEGER, ""ExpiryDate"" TEXT, ""Notes"" TEXT, ""ImageData"" TEXT, ""CreatedAt"" TEXT)"),
        Index("IX_Warranties_UserId", @"CREATE INDEX IF NOT EXISTS ""IX_Warranties_UserId"" ON ""Warranties"" (""UserId"", ""Id"")"),
        Table("Medicines", @"CREATE TABLE IF NOT EXISTS ""Medicines"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Name"" TEXT, ""Form"" TEXT, ""Strength"" TEXT, ""Purpose"" TEXT, ""ExpiryDate"" TEXT, ""Notes"" TEXT, ""ImageData"" TEXT, ""CreatedAt"" TEXT)"),
        Index("IX_Medicines_UserId", @"CREATE INDEX IF NOT EXISTS ""IX_Medicines_UserId"" ON ""Medicines"" (""UserId"", ""Id"")"),
        Table("Plants", @"CREATE TABLE IF NOT EXISTS ""Plants"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Name"" TEXT, ""Nickname"" TEXT, ""Species"" TEXT, ""Health"" TEXT, ""Diagnosis"" TEXT, ""Light"" TEXT, ""CareTips"" TEXT, ""WaterEveryDays"" INTEGER, ""LastWatered"" TEXT, ""ImageData"" TEXT, ""CreatedAt"" TEXT)"),
        Index("IX_Plants_UserId", @"CREATE INDEX IF NOT EXISTS ""IX_Plants_UserId"" ON ""Plants"" (""UserId"", ""Id"")"),
        // Expense Snap (was DocAgentController)
        Table("Receipts", @"CREATE TABLE IF NOT EXISTS ""Receipts"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Merchant"" TEXT, ""PurchaseDate"" TEXT, ""Currency"" TEXT, ""Total"" REAL, ""Tax"" REAL, ""PaymentMethod"" TEXT, ""Category"" TEXT, ""ItemsJson"" TEXT, ""ImageData"" TEXT, ""CreatedAt"" TEXT)"),
        Index("IX_Receipts_UserId", @"CREATE INDEX IF NOT EXISTS ""IX_Receipts_UserId"" ON ""Receipts"" (""UserId"", ""PurchaseDate"")"),
        // Kitchen (was KitchenController)
        Table("PantryItems", @"CREATE TABLE IF NOT EXISTS ""PantryItems"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Name"" TEXT, ""Category"" TEXT, ""CreatedAt"" TEXT)"),
        Index("IX_PantryItems_UserId", @"CREATE INDEX IF NOT EXISTS ""IX_PantryItems_UserId"" ON ""PantryItems"" (""UserId"", ""Id"")"),
        new AddColumnStep("PantryItems", "CaloriesPer100g", "REAL"),
        new AddColumnStep("PantryItems", "Macros", "TEXT"),
        new AddColumnStep("PantryItems", "ServingNote", "TEXT"),
        new AddColumnStep("PantryItems", "Quantity", "TEXT"),
        Table("KitchenPrefs", @"CREATE TABLE IF NOT EXISTS ""KitchenPrefs"" (""UserId"" TEXT PRIMARY KEY, ""Cuisines"" TEXT, ""SpiceLevel"" TEXT, ""DietGoal"" TEXT, ""Allergies"" TEXT, ""UpdatedAt"" TEXT)"),
        Table("MealLog", @"CREATE TABLE IF NOT EXISTS ""MealLog"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""LoggedDate"" TEXT, ""Title"" TEXT, ""Calories"" REAL, ""Protein"" REAL, ""Carbs"" REAL, ""Fat"" REAL, ""ItemsJson"" TEXT, ""HealthNote"" TEXT, ""ImageData"" TEXT, ""CreatedAt"" TEXT)"),
        Index("IX_MealLog_UserId", @"CREATE INDEX IF NOT EXISTS ""IX_MealLog_UserId"" ON ""MealLog"" (""UserId"", ""LoggedDate"")"),
        Table("ShoppingList", @"CREATE TABLE IF NOT EXISTS ""ShoppingList"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Name"" TEXT, ""Checked"" INTEGER NOT NULL DEFAULT 0, ""CreatedAt"" TEXT)"),
        Index("IX_ShoppingList_UserId", @"CREATE INDEX IF NOT EXISTS ""IX_ShoppingList_UserId"" ON ""ShoppingList"" (""UserId"", ""Id"")"),
        // Study Studio (was StudyController)
        Table("StudyDocs", @"CREATE TABLE IF NOT EXISTS ""StudyDocs"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""StyleId"" TEXT NOT NULL, ""Topic"" TEXT, ""Title"" TEXT, ""DataJson"" TEXT NOT NULL, ""CreatedAt"" TEXT)"),
        Index("IX_StudyDocs_UserId", @"CREATE INDEX IF NOT EXISTS ""IX_StudyDocs_UserId"" ON ""StudyDocs"" (""UserId"", ""Id"")"),
        // Wardrobe (was WardrobeController)
        Table("WardrobeItems", @"CREATE TABLE IF NOT EXISTS ""WardrobeItems"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Name"" TEXT, ""Category"" TEXT, ""Colors"" TEXT, ""Pattern"" TEXT, ""Style"" TEXT, ""Seasons"" TEXT, ""Formality"" TEXT, ""Condition"" TEXT, ""CareTip"" TEXT, ""ImageData"" TEXT, ""BoughtDate"" TEXT, ""Notes"" TEXT, ""Status"" TEXT NOT NULL DEFAULT 'active', ""CreatedAt"" TEXT, ""DiscardedAt"" TEXT)"),
        Index("IX_WardrobeItems_UserId", @"CREATE INDEX IF NOT EXISTS ""IX_WardrobeItems_UserId"" ON ""WardrobeItems"" (""UserId"", ""Status"", ""Id"")"),
        Table("WardrobeProfiles", @"CREATE TABLE IF NOT EXISTS ""WardrobeProfiles"" (""UserId"" TEXT PRIMARY KEY, ""BodyAdvice"" TEXT, ""UpdatedAt"" TEXT)"),
        new AddColumnStep("WardrobeProfiles", "Presentation", "TEXT"),
        new AddColumnStep("WardrobeProfiles", "FavColors", "TEXT"),
        new AddColumnStep("WardrobeProfiles", "AvoidColors", "TEXT"),
        new AddColumnStep("WardrobeProfiles", "SkinTone", "TEXT"),
    };

    // ── Columns added to tables after they first shipped ────────────────────
    // (table, column, SQLite definition, Postgres definition if different).
    // Most are EF-mapped and already present on any database built by a
    // migration; they stay for databases that predate those migrations.
    private static readonly (string Table, string Column, string Sqlite, string? Postgres)[] AddedColumns =
    {
    };
}
