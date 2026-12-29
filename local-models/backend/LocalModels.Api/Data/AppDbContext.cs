using Microsoft.EntityFrameworkCore;
using LocalModels.Api.Models;

namespace LocalModels.Api.Data;

/// <summary>This app's own database: only the owner account. Models live in Ollama.</summary>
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
            e.Property(u => u.IsActive).HasDefaultValue(true).ValueGeneratedNever();
            e.Property(u => u.TokenVersion).HasDefaultValue(0).ValueGeneratedNever();
        });
    }
}
