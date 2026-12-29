namespace FitnessLog.Api.Data;

/// <summary>Fitness Log's tables ("{PK}" is the provider's auto-increment key).</summary>
public static class AppTables
{
    public static readonly string[] Statements =
    [
        @"CREATE TABLE IF NOT EXISTS ""FitnessWorkouts"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Date"" TEXT NOT NULL, ""Type"" TEXT NOT NULL, ""DurationMin"" REAL, ""Effort"" INTEGER, ""Notes"" TEXT, ""EntriesJson"" TEXT NOT NULL, ""CreatedAt"" TEXT NOT NULL, ""UpdatedAt"" TEXT NOT NULL)",
        @"CREATE INDEX IF NOT EXISTS ""IX_FitnessWorkouts_UserId"" ON ""FitnessWorkouts"" (""UserId"", ""Date"")",
        @"CREATE TABLE IF NOT EXISTS ""FitnessExercises"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Name"" TEXT NOT NULL, ""Kind"" TEXT NOT NULL, ""Muscle"" TEXT, ""CreatedAt"" TEXT NOT NULL)",
        @"CREATE INDEX IF NOT EXISTS ""IX_FitnessExercises_UserId"" ON ""FitnessExercises"" (""UserId"")",
        @"CREATE TABLE IF NOT EXISTS ""FitnessRoutines"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Name"" TEXT NOT NULL, ""Type"" TEXT NOT NULL, ""EntriesJson"" TEXT NOT NULL, ""CreatedAt"" TEXT NOT NULL)",
        @"CREATE INDEX IF NOT EXISTS ""IX_FitnessRoutines_UserId"" ON ""FitnessRoutines"" (""UserId"")",
        @"CREATE TABLE IF NOT EXISTS ""FitnessBodyWeights"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Date"" TEXT NOT NULL, ""WeightKg"" REAL NOT NULL, ""CreatedAt"" TEXT NOT NULL)",
        @"CREATE INDEX IF NOT EXISTS ""IX_FitnessBodyWeights_UserId"" ON ""FitnessBodyWeights"" (""UserId"", ""Date"")",
        @"CREATE TABLE IF NOT EXISTS ""FitnessSettings"" (""UserId"" TEXT NOT NULL PRIMARY KEY, ""Unit"" TEXT NOT NULL, ""UpdatedAt"" TEXT NOT NULL)",
    ];
}
