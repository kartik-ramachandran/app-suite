using Microsoft.EntityFrameworkCore;
using PetCare.Api.Services;

namespace PetCare.Api.Data;

/// <summary>The feature tables: raw SQL, created if missing, never dropped.</summary>
public static class Schema
{
    private const string PK = "INTEGER PRIMARY KEY AUTOINCREMENT";

    public static IEnumerable<string> Statements()
    {
        yield return $@"CREATE TABLE IF NOT EXISTS ""Pets"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""Name"" TEXT, ""Species"" TEXT, ""Breed"" TEXT, ""Sex"" TEXT, ""BirthDate"" TEXT, ""Microchip"" TEXT, ""VetClinic"" TEXT, ""VetPhone"" TEXT,
            ""InsurancePolicy"" TEXT, ""Notes"" TEXT, ""ImageData"" TEXT, ""CreatedAt"" TEXT, ""UpdatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_Pets_UserId"" ON ""Pets"" (""UserId"", ""Id"")";

        yield return $@"CREATE TABLE IF NOT EXISTS ""PetTreatments"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""PetId"" INTEGER NOT NULL, ""Kind"" TEXT, ""Name"" TEXT, ""DateGiven"" TEXT, ""IntervalValue"" INTEGER, ""IntervalUnit"" TEXT,
            ""NextDue"" TEXT, ""Notes"" TEXT, ""CreatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_PetTreatments_UserId"" ON ""PetTreatments"" (""UserId"", ""PetId"")";

        yield return $@"CREATE TABLE IF NOT EXISTS ""PetVisits"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""PetId"" INTEGER NOT NULL, ""VisitDate"" TEXT, ""Reason"" TEXT, ""Diagnosis"" TEXT, ""Cost"" REAL, ""Currency"" TEXT, ""Notes"" TEXT,
            ""ImageData"" TEXT, ""CreatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_PetVisits_UserId"" ON ""PetVisits"" (""UserId"", ""PetId"")";

        yield return $@"CREATE TABLE IF NOT EXISTS ""PetMedications"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""PetId"" INTEGER NOT NULL, ""Name"" TEXT, ""Dose"" TEXT, ""Schedule"" TEXT, ""EveryDays"" INTEGER, ""Times"" TEXT,
            ""StartDate"" TEXT, ""EndDate"" TEXT, ""Notes"" TEXT, ""CreatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_PetMedications_UserId"" ON ""PetMedications"" (""UserId"", ""PetId"")";

        yield return $@"CREATE TABLE IF NOT EXISTS ""PetMedicationDoses"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""MedicationId"" INTEGER NOT NULL, ""GivenAt"" TEXT, ""CreatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_PetMedicationDoses_UserId"" ON ""PetMedicationDoses"" (""UserId"", ""MedicationId"")";

        yield return $@"CREATE TABLE IF NOT EXISTS ""PetWeights"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL,
            ""PetId"" INTEGER NOT NULL, ""WeighedOn"" TEXT, ""Weight"" REAL, ""Unit"" TEXT, ""CreatedAt"" TEXT)";
        yield return @"CREATE INDEX IF NOT EXISTS ""IX_PetWeights_UserId"" ON ""PetWeights"" (""UserId"", ""PetId"")";

        foreach (var s in AtriumUpcoming.Schema()) yield return s;
    }

    public static async Task EnsureAsync(AppDbContext db)
    {
        foreach (var sql in Statements()) await db.Database.ExecuteSqlRawAsync(sql);
    }
}
