namespace tms_backend.Catalogue;

/// <summary>
/// Read access to the kiosk catalogue - the authoritative list of kiosks, distinct from the
/// per-game kiosk references in package metadata. Same standing as <see cref="IGameCatalogue"/>:
/// the backing store is not finalized yet.
/// </summary>
public interface IKioskCatalogue
{
    /// <summary>Lists kiosks; <paramref name="search"/> is an optional fulltext filter.</summary>
    Task<IReadOnlyList<Kiosk>> ListAsync(string? search = null, CancellationToken cancellationToken = default);
}
