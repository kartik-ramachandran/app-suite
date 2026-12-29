using Microsoft.EntityFrameworkCore;
using HomeGarage.Api.Services;

namespace HomeGarage.Api.Data;

/// <summary>The feature tables: raw SQL, created if missing, never dropped.</summary>
public static class Schema
{
    private const string PK = "INTEGER PRIMARY KEY AUTOINCREMENT";

    public static IEnumerable<string> Statements()
    {
        yield return $@"CREATE TABLE IF NOT EXISTS ""HomeLogVehicles"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""Name"" TEXT, ""Make"" TEXT, ""Model"" TEXT, ""Year"" INTEGER, ""Plate"" TEXT, ""Vin"" TEXT, ""DistanceUnit"" TEXT,
            ""RegistrationExpiry"" TEXT, ""InspectionExpiry"" TEXT, ""InsuranceRenewal"" TEXT, ""Insurer"" TEXT,
            ""ServiceEveryMonths"" INTEGER, ""ServiceEveryDistance"" INTEGER, ""Notes"" TEXT, ""CreatedAt"" TEXT, ""UpdatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_HomeLogVehicles_UserId"" ON ""HomeLogVehicles"" (""UserId"", ""Id"")";

        yield return $@"CREATE TABLE IF NOT EXISTS ""HomeLogOdometer"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""VehicleId"" INTEGER NOT NULL, ""ReadingDate"" TEXT, ""Odometer"" INTEGER, ""CreatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_HomeLogOdometer_UserId"" ON ""HomeLogOdometer"" (""UserId"", ""VehicleId"")";

        yield return $@"CREATE TABLE IF NOT EXISTS ""HomeLogServices"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""VehicleId"" INTEGER NOT NULL, ""ServiceDate"" TEXT, ""Odometer"" INTEGER, ""WorkDone"" TEXT, ""Cost"" REAL, ""Currency"" TEXT,
            ""Garage"" TEXT, ""ImageData"" TEXT, ""CreatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_HomeLogServices_UserId"" ON ""HomeLogServices"" (""UserId"", ""VehicleId"")";

        yield return $@"CREATE TABLE IF NOT EXISTS ""HomeLogTasks"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""Name"" TEXT, ""EveryMonths"" INTEGER, ""LastDone"" TEXT, ""NextDue"" TEXT, ""Notes"" TEXT, ""CreatedAt"" TEXT, ""UpdatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_HomeLogTasks_UserId"" ON ""HomeLogTasks"" (""UserId"", ""NextDue"")";

        yield return $@"CREATE TABLE IF NOT EXISTS ""HomeLogTaskDone"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""TaskId"" INTEGER NOT NULL, ""DoneOn"" TEXT, ""Notes"" TEXT, ""CreatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_HomeLogTaskDone_UserId"" ON ""HomeLogTaskDone"" (""UserId"", ""TaskId"")";

        foreach (var s in AtriumUpcoming.Schema()) yield return s;
    }

    public static async Task EnsureAsync(AppDbContext db)
    {
        foreach (var sql in Statements()) await db.Database.ExecuteSqlRawAsync(sql);
    }
}
