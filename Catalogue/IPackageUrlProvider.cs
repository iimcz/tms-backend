namespace tms_backend.Catalogue;

/// <summary>
/// Mints presigned S3-compatible download URLs for packages and kiosks. The production source
/// is not decided yet (PLAN.md deferred item - probably this backend); import fan-out and
/// copy-from-PC both depend on it, hence the seam.
/// </summary>
public interface IPackageUrlProvider
{
    /// <summary>Mints a presigned download URL for the given game package.</summary>
    Task<string> GetPackageUrlAsync(GamePackage package, CancellationToken cancellationToken = default);

    /// <summary>Mints a presigned download URL for the given kiosk disk image.</summary>
    Task<string> GetKioskUrlAsync(Kiosk kiosk, CancellationToken cancellationToken = default);
}

/// <summary>
/// Placeholder until the URL production decision lands. Throws so the import/copy endpoints
/// surface a clear failure instead of quietly importing dead URLs.
/// </summary>
public sealed class PlaceholderPackageUrlProvider : IPackageUrlProvider
{
    public Task<string> GetPackageUrlAsync(GamePackage package, CancellationToken cancellationToken = default) =>
        throw new NotImplementedException(
            "Presigned URL production is not implemented yet - see PLAN.md, deferred placeholders.");

    public Task<string> GetKioskUrlAsync(Kiosk kiosk, CancellationToken cancellationToken = default) =>
        throw new NotImplementedException(
            "Presigned URL production is not implemented yet - see PLAN.md, deferred placeholders.");
}
