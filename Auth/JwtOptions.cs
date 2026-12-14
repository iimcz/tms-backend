using System.ComponentModel.DataAnnotations;

namespace tms_backend.Auth;

/// <summary>JWT issuance/validation settings, bound from the <c>Jwt</c> configuration section.</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>Token issuer (<c>iss</c> claim); remote stations validate against this value.</summary>
    [Required]
    public string Issuer { get; set; } = string.Empty;

    /// <summary>Expected token audience (<c>aud</c> claim).</summary>
    [Required]
    public string Audience { get; set; } = string.Empty;

    /// <summary>
    /// Path to the RSA private key file (PEM format). If the file does not exist, a new
    /// 2048-bit key pair is generated on startup and written here. The private key never
    /// leaves this machine — remote stations fetch only the public key via the JWKS endpoint.
    /// </summary>
    [Required]
    public string PrivateKeyPath { get; set; } = string.Empty;

    /// <summary>
    /// Key ID included in the JWT header (<c>kid</c>) and the JWKS. Change this when rotating
    /// keys so verifiers can distinguish old and new keys during a transition period.
    /// </summary>
    [Required]
    public string KeyId { get; set; } = string.Empty;

    /// <summary>Access token lifetime; kept short because refresh tokens cover longer sessions.</summary>
    [Range(1, int.MaxValue)]
    public int AccessTokenLifetimeMinutes { get; set; } = 15;

    /// <summary>Refresh token lifetime in days; rotated on every use.</summary>
    [Range(1, int.MaxValue)]
    public int RefreshTokenLifetimeDays { get; set; } = 7;
}
