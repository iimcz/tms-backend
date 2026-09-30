using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using tms_backend.Catalogue;
using tms_backend.Data;
using tms_backend.Data.Entities;

namespace tms_backend.Endpoints;

/// <summary>
/// Lookups and small utilities shared by the orchestration endpoint groups (catalogue, PC
/// state, import actions): resolving entities by their natural keys and the shared
/// unreachable-PC response.
/// </summary>
internal static class OrchestrationHelpers
{
    public static async Task<RemotePc?> FindPcAsync(
        AppDbContext dbContext, string deviceId, CancellationToken cancellationToken)
    {
        var normalized = deviceId.Trim().ToLowerInvariant();
        return await dbContext.RemotePcs
            .AsNoTracking()
            .SingleOrDefaultAsync(pc => pc.DeviceId == normalized, cancellationToken);
    }

    public static async Task<GamePackage?> FindGameAsync(
        IGameCatalogue gameCatalogue, string gameId, CancellationToken cancellationToken)
    {
        var games = await gameCatalogue.ListAsync(cancellationToken: cancellationToken);
        return games.FirstOrDefault(g => string.Equals(g.Id, gameId, StringComparison.OrdinalIgnoreCase));
    }

    public static async Task<Catalogue.Kiosk?> FindKioskAsync(
        IKioskCatalogue kioskCatalogue, string kioskId, CancellationToken cancellationToken)
    {
        var kiosks = await kioskCatalogue.ListAsync(cancellationToken: cancellationToken);
        return kiosks.FirstOrDefault(k => string.Equals(k.Id, kioskId, StringComparison.OrdinalIgnoreCase));
    }

    public static List<string> NormalizeDeviceIds(IEnumerable<string>? deviceIds) =>
        deviceIds?
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim().ToLowerInvariant())
            .Distinct()
            .ToList() ?? [];

    public static List<string> NormalizeRoles(IEnumerable<string>? roles) =>
        roles?
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Select(role => role.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];

    public static IResult Unreachable(string deviceId, RpcException ex) =>
        Results.Json(new { message = $"PC '{deviceId}' is unreachable: {ex.Status.Detail}" },
            statusCode: StatusCodes.Status502BadGateway);
}
