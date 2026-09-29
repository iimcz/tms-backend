namespace tms_backend.Data.Entities;

/// <summary>
/// A refresh token issued to a user. The token itself is opaque (random) and is never stored;
/// only its SHA-256 hash is persisted. Tokens are rotated on every refresh, and reuse of a
/// revoked token revokes all remaining tokens of the user (assumed compromise).
/// </summary>
public class RefreshToken
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public ApplicationUser User { get; set; } = null!;

    /// <summary>SHA-256 hash (hex) of the refresh token handed to the client.</summary>
    public string TokenHash { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }
}
