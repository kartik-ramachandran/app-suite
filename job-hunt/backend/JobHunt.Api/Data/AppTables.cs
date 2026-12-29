namespace JobHunt.Api.Data;

/// <summary>Job Hunt's tables ("{PK}" is the provider's auto-increment key).</summary>
public static class AppTables
{
    public static readonly string[] Statements =
    [
        @"CREATE TABLE IF NOT EXISTS ""JobCvs"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Title"" TEXT NOT NULL, ""Body"" TEXT NOT NULL, ""SourceName"" TEXT, ""CreatedAt"" TEXT NOT NULL, ""UpdatedAt"" TEXT NOT NULL)",
        @"CREATE INDEX IF NOT EXISTS ""IX_JobCvs_UserId"" ON ""JobCvs"" (""UserId"", ""Id"")",
        @"CREATE TABLE IF NOT EXISTS ""JobAds"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Title"" TEXT NOT NULL, ""Company"" TEXT, ""Url"" TEXT, ""Body"" TEXT NOT NULL, ""CreatedAt"" TEXT NOT NULL)",
        @"CREATE INDEX IF NOT EXISTS ""IX_JobAds_UserId"" ON ""JobAds"" (""UserId"", ""Id"")",
        @"CREATE TABLE IF NOT EXISTS ""JobTailorings"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""CvId"" INTEGER, ""AdId"" INTEGER, ""Title"" TEXT NOT NULL, ""OriginalText"" TEXT NOT NULL, ""ResultJson"" TEXT NOT NULL, ""CreatedAt"" TEXT NOT NULL)",
        @"CREATE INDEX IF NOT EXISTS ""IX_JobTailorings_UserId"" ON ""JobTailorings"" (""UserId"", ""Id"")",
        @"CREATE TABLE IF NOT EXISTS ""JobApplications"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""Company"" TEXT NOT NULL, ""Role"" TEXT NOT NULL, ""AdUrl"" TEXT, ""AdId"" INTEGER, ""Status"" TEXT NOT NULL, ""AppliedDate"" TEXT, ""FollowUpDate"" TEXT, ""InterviewDate"" TEXT, ""Contacts"" TEXT, ""Notes"" TEXT, ""CvId"" INTEGER, ""TailoringId"" INTEGER, ""CreatedAt"" TEXT NOT NULL, ""UpdatedAt"" TEXT NOT NULL)",
        @"CREATE INDEX IF NOT EXISTS ""IX_JobApplications_UserId"" ON ""JobApplications"" (""UserId"", ""Status"")",
        @"CREATE TABLE IF NOT EXISTS ""JobPractice"" (""Id"" {PK}, ""UserId"" TEXT NOT NULL, ""ApplicationId"" INTEGER NOT NULL, ""ItemsJson"" TEXT NOT NULL, ""CreatedAt"" TEXT NOT NULL, ""UpdatedAt"" TEXT NOT NULL)",
        @"CREATE INDEX IF NOT EXISTS ""IX_JobPractice_UserId"" ON ""JobPractice"" (""UserId"", ""ApplicationId"")",
    ];
}
