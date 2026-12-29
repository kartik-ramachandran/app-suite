using Microsoft.EntityFrameworkCore;
using ContractExplainer.Api.Models;

namespace ContractExplainer.Api.Data;

/// <summary>
/// Only Users is an EF entity. The module tables (TravelGuides, UserTravelPrefs,
/// WardrobeItems, WardrobeProfiles, WardrobeOutfits) are raw-SQL tables created
/// with CREATE TABLE IF NOT EXISTS — same pattern as the parent app, which keeps
/// this project entirely free of EF migrations.
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.HasKey(u => u.Id);
            e.HasIndex(u => u.Email).IsUnique();
            // Database defaults, so SchemaReconciler fills these in for users who already
            // exist: still active, and on version 0 like tokens issued without a "tv" claim.
            // ValueGeneratedNever: always write the value on insert, because a column that was
            // already there (IsActive) has no default in databases made by earlier versions.
            e.Property(u => u.IsActive).HasDefaultValue(true).ValueGeneratedNever();
            e.Property(u => u.TokenVersion).HasDefaultValue(0).ValueGeneratedNever();
        });
    }
}
