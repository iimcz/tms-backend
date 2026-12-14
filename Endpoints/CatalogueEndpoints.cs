using tms_backend.Auth;
using tms_backend.Catalogue;

namespace tms_backend.Endpoints;

/// <summary>
/// Admin-only catalogue browsing; a search passthrough to the catalogue interfaces
/// (placeholder-backed until the remote store's spec is known).
/// </summary>
public static class CatalogueEndpoints
{
    /// <summary>Maps <c>GET /api/catalogue/games</c> and <c>GET /api/catalogue/kiosks</c> (admin-only).</summary>
    public static IEndpointRouteBuilder MapCatalogueEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/catalogue").WithTags("Catalogue");
        group.RequireAuthorization(AppPolicies.Administrator);

        group.MapGet("/games", ListGamesAsync);
        group.MapGet("/kiosks", ListKiosksAsync);

        return app;
    }

    private static async Task<IResult> ListGamesAsync(
        string? search,
        IGameCatalogue gameCatalogue,
        CancellationToken cancellationToken)
    {
        var games = await gameCatalogue.ListAsync(search, cancellationToken);
        return Results.Ok(games);
    }

    private static async Task<IResult> ListKiosksAsync(
        string? search,
        IKioskCatalogue kioskCatalogue,
        CancellationToken cancellationToken)
    {
        var kiosks = await kioskCatalogue.ListAsync(search, cancellationToken);
        return Results.Ok(kiosks);
    }
}
