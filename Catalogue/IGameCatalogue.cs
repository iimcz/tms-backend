namespace tms_backend.Catalogue;

/// <summary>
/// Read access to the game catalogue. The backing store is not finalized - currently a fixed
/// set maintained in a git repo, later a remote store - so dependents must not assume ordering,
/// freshness or pagination semantics.
/// </summary>
public interface IGameCatalogue
{
    /// <summary>Lists packages; <paramref name="search"/> is an optional fulltext filter.</summary>
    Task<IReadOnlyList<GamePackage>> ListAsync(string? search = null, CancellationToken cancellationToken = default);
}
