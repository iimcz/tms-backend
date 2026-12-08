using tms_backend.MCPTools.RAG;

namespace tms_backend.Catalogue.CollectiveAccess.Models;

public record GamePackage(
    int Id,
    string Idno,
    IList<Bundle> Bundles
);

internal sealed record DigitalObject(int Id, string? Idno, IList<Bundle> Bundles)
{
    public string ObjectType => Bundles.GetOptionalBundleValue(BundleCodes.ObjectDigitalObjectType);
    public string Filename => Path.GetFileName(Bundles.GetOptionalBundleValue(BundleCodes.ObjectFileName)
        .Replace('\\', '/')).Trim();

    public bool IsParatextDocument => ObjectType is "unplayable_paratext" or "unplayable_paratexts" &&
        Filename.Length <= 255 && !Filename.Any(char.IsControl) && RagDocumentTypes.MediaTypeFor(Filename) is not null;
}

internal sealed record ArchiveOccurrence(int Id, string? Idno, IList<Bundle> Bundles);
