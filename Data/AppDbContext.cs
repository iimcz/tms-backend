using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using tms_backend.Data.Entities;

namespace tms_backend.Data;

/// <summary>
/// EF Core context for the TMS backend: ASP.NET Identity (Guid keys) plus the app's own sets.
/// Indexes and column limits live in <see cref="OnModelCreating"/>.
/// </summary>
public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>(options)
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    /// <summary>Registered game machines; the source IP captured at registration drives gRPC dialing.</summary>
    public DbSet<RemotePc> RemotePcs => Set<RemotePc>();

    /// <summary>Chat documents (archive digital objects and user uploads) with their indexing state.</summary>
    public DbSet<ChatDocument> ChatDocuments => Set<ChatDocument>();

    /// <summary>Conversations a user has closed; closed conversations reject new sessions/turns.</summary>
    public DbSet<ClosedChatConversation> ClosedChatConversations => Set<ClosedChatConversation>();

    /// <summary>Personal MCP bearer tokens; only the SHA-256 hash of the secret is stored.</summary>
    public DbSet<McpPersonalToken> McpPersonalTokens => Set<McpPersonalToken>();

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

        builder.Entity<ChatDocument>(b =>
        {
            b.Property(d => d.OriginalFilename).HasMaxLength(255);
            b.Property(d => d.NormalizedFilename).HasMaxLength(255);
            b.Property(d => d.MediaType).HasMaxLength(100);
            b.Property(d => d.Origin).HasMaxLength(20);
            b.Property(d => d.Status).HasMaxLength(20);
            b.HasIndex(d => new { d.UploaderId, d.ConversationId });
            b.HasIndex(d => new { d.Status, d.CreatedAt });
            b.HasIndex(d => d.NormalizedFilename);
            b.HasIndex(d => d.ArchiveObjectId).IsUnique();
            b.HasIndex(d => new { d.DeletedAt, d.RemovedAt });
        });

        builder.Entity<ClosedChatConversation>().HasKey(c => new { c.UserId, c.ConversationId });

        builder.Entity<McpPersonalToken>(b =>
        {
            b.Property(t => t.Name).HasMaxLength(100);
            b.Property(t => t.SecretHash).HasMaxLength(64);
            b.HasIndex(t => t.SecretHash).IsUnique();
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.UserId);
        });
    }
}
