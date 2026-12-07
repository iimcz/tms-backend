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
        Filename.Length <= 255 && !Filename.Any(char.IsControl) && DocumentMediaType(Filename) is not null;

    public static string? DocumentMediaType(string filename) => Path.GetExtension(filename).ToLowerInvariant() switch
    {
        ".txt" or ".csv" or ".tsv" => "text/plain",
        ".md" => "text/markdown",
        ".pdf" => "application/pdf",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".html" or ".htm" => "text/html",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        _ => null,
    };
}

internal sealed record ArchiveOccurrence(int Id, string? Idno, IList<Bundle> Bundles);
