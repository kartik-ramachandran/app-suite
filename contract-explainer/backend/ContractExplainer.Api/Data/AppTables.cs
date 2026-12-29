namespace ContractExplainer.Api.Data;

/// <summary>
/// Contract Explainer's tables ("{PK}" is the provider's auto-increment key).
/// ContractDates.Computed: 0 = stated in the contract, 1 = computed here (e.g. a notice deadline), 2 = added by the user.
/// </summary>
public static class AppTables
{
    public static readonly string[] Statements =
    [
        @"CREATE TABLE IF NOT EXISTS ""Contracts"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Title"" TEXT NOT NULL, ""FileName"" TEXT NOT NULL, ""ContractType"" TEXT, ""Body"" TEXT NOT NULL, ""TextFromImages"" INTEGER NOT NULL DEFAULT 0, ""AnalysisJson"" TEXT, ""FileData"" TEXT NOT NULL, ""CreatedAt"" TEXT NOT NULL)",
        @"CREATE INDEX IF NOT EXISTS ""IX_Contracts_UserId"" ON ""Contracts"" (""UserId"", ""Id"")",
        @"CREATE TABLE IF NOT EXISTS ""ContractDates"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""ContractId"" INTEGER NOT NULL, ""Label"" TEXT NOT NULL, ""Kind"" TEXT NOT NULL, ""Date"" TEXT NOT NULL, ""Confirmed"" INTEGER NOT NULL DEFAULT 0, ""Computed"" INTEGER NOT NULL DEFAULT 0, ""Rule"" TEXT, ""CreatedAt"" TEXT NOT NULL)",
        @"CREATE INDEX IF NOT EXISTS ""IX_ContractDates_UserId"" ON ""ContractDates"" (""UserId"", ""ContractId"")",
    ];
}
