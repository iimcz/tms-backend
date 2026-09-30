namespace tms_backend.Catalogue;

/// <summary>
/// Placeholder implementations until the remote store's spec is known (auth, pagination, search
/// syntax). They return nothing so dependents - catalogue endpoints, the import flow - can be
/// built and exercised end-to-end before a real implementation exists.
/// </summary>
public sealed class PlaceholderGameCatalogue : IGameCatalogue
{
    public Task<IReadOnlyList<GamePackage>> ListAsync(string? search = null, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<GamePackage>>([]);
}

public sealed class PlaceholderKioskCatalogue : IKioskCatalogue
{
    public Task<IReadOnlyList<Kiosk>> ListAsync(string? search = null, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Kiosk>>([]);
}
