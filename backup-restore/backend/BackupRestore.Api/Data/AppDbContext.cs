using Microsoft.EntityFrameworkCore;
using BackupRestore.Api.Models;

namespace BackupRestore.Api.Data;

/// <summary>
/// This app's own database: the owner account, the backups made, and the
/// scheduled-backup settings. The other apps' data is never stored here.
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<BackupRun> BackupRuns => Set<BackupRun>();
    public DbSet<ScheduleSettings> ScheduleSettings => Set<ScheduleSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.HasKey(u => u.Id);
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.IsActive).HasDefaultValue(true).ValueGeneratedNever();
            e.Property(u => u.TokenVersion).HasDefaultValue(0).ValueGeneratedNever();
        });
        modelBuilder.Entity<BackupRun>(e =>
        {
            e.HasKey(r => r.Id);
            e.HasIndex(r => r.CreatedAt);
        });
        modelBuilder.Entity<ScheduleSettings>(e =>
        {
            e.HasKey(s => s.Id);
            e.Property(s => s.Id).ValueGeneratedNever();
        });

        // Every time is stored as UTC and read back marked UTC, so the page gets "…Z" and shows local time correctly.
        var utc = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
            v => v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        foreach (var prop in entity.GetProperties().Where(p => p.ClrType == typeof(DateTime) || p.ClrType == typeof(DateTime?)))
            prop.SetValueConverter(utc);
    }
}
