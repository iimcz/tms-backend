using System.ComponentModel.DataAnnotations;

namespace tms_backend.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required]
    public string Issuer { get; set; } = string.Empty;

    [Required]
    public string Audience { get; set; } = string.Empty;

    /// <summary>Move to user-secrets or environment variables outside development.</summary>
    [Required]
    [MinLength(32)]
    public string Secret { get; set; } = string.Empty;

    [Range(1, int.MaxValue)]
    public int AccessTokenLifetimeMinutes { get; set; } = 15;

    [Range(1, int.MaxValue)]
    public int RefreshTokenLifetimeDays { get; set; } = 7;
}
