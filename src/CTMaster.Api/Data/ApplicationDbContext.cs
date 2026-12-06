using CTMaster.Api.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CTMaster.Api.Data;

/// <summary>
/// The single EF Core Code First context for CTMaster. It holds the venue and
/// booking data and the ASP.NET Identity tables (users, roles), so there is one
/// migration history and the API can check credentials when it issues a JWT.
/// </summary>
public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Venue> Venues => Set<Venue>();
    public DbSet<Reservation> Reservations => Set<Reservation>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        // Identity tables first, then our own configuration.
        base.OnModelCreating(builder);

        builder.Entity<Category>(entity =>
        {
            entity.HasIndex(c => c.Name).IsUnique();
        });

        builder.Entity<Venue>(entity =>
        {
            entity.HasIndex(v => v.Name).IsUnique();

            // A category that still has venues cannot be deleted.
            entity.HasOne(v => v.Category)
                  .WithMany(c => c.Venues)
                  .HasForeignKey(v => v.CategoryId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Reservation>(entity =>
        {
            // Stored as text ("Approved") so the table is readable in SSMS / Azure.
            entity.Property(r => r.Status)
                  .HasConversion<string>()
                  .HasMaxLength(20);

            // Venues with reservations are deactivated, not deleted, to keep history.
            entity.HasOne(r => r.Venue)
                  .WithMany(v => v.Reservations)
                  .HasForeignKey(r => r.VenueId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.User)
                  .WithMany(u => u.Reservations)
                  .HasForeignKey(r => r.UserId)
                  .OnDelete(DeleteBehavior.Restrict);

            // Speeds up the overlap query: same venue, same status, time range.
            entity.HasIndex(r => new { r.VenueId, r.Status, r.StartTime, r.EndTime });

            // "My reservations" query.
            entity.HasIndex(r => r.UserId);

            // Defence in depth: the database itself refuses an empty or reversed slot.
            entity.ToTable(t => t.HasCheckConstraint(
                "CK_Reservations_EndAfterStart", "[EndTime] > [StartTime]"));
        });
    }
}
