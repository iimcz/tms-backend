using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using tms_backend.Data.Entities;

namespace tms_backend.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>(options)
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<RemotePc> RemotePcs => Set<RemotePc>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // TMS accounts are opaque system accounts: drop the unused personal-data columns
        // inherited from IdentityUser (first/last name were never part of IdentityUser's
        // schema; the phone-number columns are removed here).
        builder.Entity<ApplicationUser>(b =>
        {
            b.Ignore(u => u.PhoneNumber);
            b.Ignore(u => u.PhoneNumberConfirmed);
        });

        builder.Entity<RefreshToken>(b =>
        {
            b.Property(t => t.TokenHash).HasMaxLength(64);

            b.HasIndex(t => t.TokenHash).IsUnique();
            b.HasIndex(t => t.UserId);

            b.HasOne(t => t.User)
                .WithMany(u => u.RefreshTokens)
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RemotePc>(b =>
        {
            // DeviceId is normalized (trimmed, lower-invariant) on write, so a plain unique
            // index gives case-insensitive uniqueness without a citext dependency.
            b.Property(p => p.DeviceId).HasMaxLength(200);
            b.HasIndex(p => p.DeviceId).IsUnique();
        });
    }
}
