using tms_backend.Catalogue.CollectiveAccess.Models;
using CaGamePackage = tms_backend.Catalogue.CollectiveAccess.Models.GamePackage;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>
/// Game catalogue implementation that fetches data from CollectiveAccess.
/// </summary>
public sealed class CollectiveAccessGameCatalogue : IGameCatalogue
{
    private readonly SearchClient _searchClient;

    public CollectiveAccessGameCatalogue(SearchClient searchClient)
    {
        _searchClient = searchClient;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GamePackage>> ListAsync(string? search = null, CancellationToken cancellationToken = default)
    {
        var caPackages = await _searchClient.GetGamePackages(search ?? "*", cancellationToken);

        var packages = new List<GamePackage>();
        foreach (CaGamePackage caPackage in caPackages)
        {
            var id = caPackage.Id;
            var name = caPackage.Bundles.GetOptionalBundleValue(BundleCodes.ObjectLabel);
            packages.Add(new GamePackage(id.ToString(), name));
        }

        return packages;
    }
}
