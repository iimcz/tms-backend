using System.ComponentModel.DataAnnotations;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>
/// S3-compatible remote storage settings (MinIO), bound from the <c>RemoteStorageOptions</c>
/// section. Folder names are the object-key prefixes inside <see cref="DigitalObjectBucket"/>.
/// </summary>
public sealed class RemoteStorageOptions
{
    public const string SectionName = "RemoteStorageOptions";

    [Required]
    public string S3BaseUrl { get; set; } = String.Empty;

    [Required]
    public string S3AccessKey { get; set; } = String.Empty;

    [Required]
    public string S3SecretKey { get; set; } = String.Empty;

    [Required]
    public string DigitalObjectBucket { get; set; } = String.Empty;

    public string Region { get; set; } = String.Empty;

    public string PlayableFolder { get; set; } = "playables";

    public string ArtefactFolder { get; set; } = "artefacts";

    public string ModificationFolder { get; set; } = "mods";

    public string ParatextFolder { get; set; } = "paratexts";

    public string KioskFolder { get; set; } = "kiosks";
}
