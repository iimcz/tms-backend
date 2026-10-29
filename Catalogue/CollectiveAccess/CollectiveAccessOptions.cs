using System.ComponentModel.DataAnnotations;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>
/// Options for configuring CollectiveAccess API access.
/// </summary>
public sealed class CollectiveAccessOptions
{
    public const string SectionName = "CollectiveAccessAPI";

    [Required]
    public string BaseUrl { get; set; } = string.Empty;

    [Required]
    public string Username { get; set; } = string.Empty;

    [Required]
    public string Password { get; set; } = string.Empty;

    public TimeSpan TokenValidity { get; set; } = TimeSpan.FromMinutes(5);
}
