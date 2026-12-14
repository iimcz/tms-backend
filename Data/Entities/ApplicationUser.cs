using Microsoft.AspNetCore.Identity;

namespace tms_backend.Data.Entities;

/// <summary>
/// User account for the TMS management system. Intentionally lean: TMS accounts are opaque
/// system accounts, so no personal-data fields (first name, last name, phone, ...) exist on
/// this model, and the unused phone-number columns inherited from <c>IdentityUser</c> are
/// removed from the schema in <see cref="AppDbContext.OnModelCreating"/>.
/// </summary>
public class ApplicationUser : IdentityUser<Guid>
{
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Updated on successful login; used for auditing, not for any auth decision.</summary>
    public DateTimeOffset? LastLoginAt { get; set; }

    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();
}

/// <summary>An ASP.NET Identity role with a creation timestamp; the well-known names live in <see cref="Auth.AppRoles"/>.</summary>
public class ApplicationRole : IdentityRole<Guid>
{
    public DateTimeOffset CreatedAt { get; set; }
}
