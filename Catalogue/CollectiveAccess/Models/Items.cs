namespace tms_backend.Catalogue.CollectiveAccess.Models;

public record GamePackage(
    int Id,
    string Idno,
    IList<Bundle> Bundles
);
