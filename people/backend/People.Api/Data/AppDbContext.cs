using Microsoft.EntityFrameworkCore;
using People.Api.Models;

namespace People.Api.Data;

/// <summary>
/// The contact book: people, logged conversations, and the AtriumUpcoming rows
/// Today reads. EnsureCreated builds the database and SchemaReconciler adds
/// anything newer, so there are no migrations.
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<Person> Persons => Set<Person>();
    public DbSet<PersonInteraction> Interactions => Set<PersonInteraction>();
    public DbSet<AtriumUpcomingEntry> AtriumUpcoming => Set<AtriumUpcomingEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.HasKey(u => u.Id);
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.IsActive).HasDefaultValue(true).ValueGeneratedNever();
            e.Property(u => u.TokenVersion).HasDefaultValue(0).ValueGeneratedNever();
        });
        modelBuilder.Entity<Person>(e =>
        {
            e.ToTable("People");
            e.Ignore(p => p.Emails); e.Ignore(p => p.Phones); e.Ignore(p => p.Tags);
            e.Property(p => p.UserId).IsRequired();
            e.Property(p => p.Name).IsRequired().HasMaxLength(200);
            e.HasIndex(p => p.UserId);
        });
        modelBuilder.Entity<PersonInteraction>(e =>
        {
            e.ToTable("PersonInteractions");
            e.HasIndex(i => new { i.UserId, i.PersonId });
        });
        modelBuilder.Entity<AtriumUpcomingEntry>(e =>
        {
            e.ToTable("AtriumUpcoming");
            e.Property(a => a.Source).IsRequired();
            e.HasIndex(a => new { a.Source, a.ItemId });
        });
    }
}
