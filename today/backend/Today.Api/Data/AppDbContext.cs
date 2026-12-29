using Microsoft.EntityFrameworkCore;
using Today.Api.Models;

namespace Today.Api.Data;

/// <summary>
/// Today's own tables. Everything shown on the page is read from the other
/// Atrium apps' databases (read-only); this database only holds the account,
/// the notification settings, the cached AI summary and pending notifications.
/// EnsureCreated builds it and SchemaReconciler adds anything newer, so there are
/// no migrations.
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<BriefingSettings> BriefingSettings => Set<BriefingSettings>();
    public DbSet<BriefingSummary> BriefingSummaries => Set<BriefingSummary>();
    public DbSet<TodayNotification> TodayNotifications => Set<TodayNotification>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.HasKey(u => u.Id);
            e.HasIndex(u => u.Email).IsUnique();
            // Database defaults, so SchemaReconciler fills these in for users who already
            // exist: still active, and on version 0 like tokens issued without a "tv" claim.
            e.Property(u => u.IsActive).HasDefaultValue(true).ValueGeneratedNever();
            e.Property(u => u.TokenVersion).HasDefaultValue(0).ValueGeneratedNever();
        });
        modelBuilder.Entity<BriefingSettings>(e =>
        {
            e.HasIndex(s => s.UserId).IsUnique();
            e.Property(s => s.UserId).IsRequired();
            e.Property(s => s.SendAt).HasMaxLength(5);
            e.Property(s => s.TimeZone).HasMaxLength(64);
        });
        modelBuilder.Entity<BriefingSummary>(e =>
        {
            e.HasIndex(s => new { s.UserId, s.Day }).IsUnique();
            e.Property(s => s.Summary).HasMaxLength(1200);
        });
        modelBuilder.Entity<TodayNotification>(e =>
        {
            e.HasIndex(n => new { n.UserId, n.Day }).IsUnique();
            e.Property(n => n.Headline).HasMaxLength(300);
        });
    }
}
