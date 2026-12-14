using System.Text.Json;
using System.Text.Json.Nodes;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using tms_backend.Auth;
using tms_backend.Catalogue;
using tms_backend.Data;
using tms_backend.Data.Entities;
using tms_backend.Grpc;
using GrpcKiosk = tms_backend.Grpc.Kiosk;
using EmptyProto = Google.Protobuf.WellKnownTypes.Empty;

namespace tms_backend.Endpoints;

/// <summary>
/// Admin-only fan-out actions over registered PCs: import/delete of games and kiosks on many
/// machines at once, and copy-from-PC. All fan-outs return per-PC results - one PC being
/// offline or erroring never fails the whole request.
/// </summary>
public static class ImportEndpoints
{
    /// <summary>Maps the admin-only fan-out groups: <c>/api/games</c>, <c>/api/kiosks</c>, and <c>POST /api/pcs/{deviceId}/copy</c>.</summary>
    public static IEndpointRouteBuilder MapImportEndpoints(this IEndpointRouteBuilder app)
    {
        var games = app.MapGroup("/api/games").WithTags("Games");
        games.RequireAuthorization(AppPolicies.Administrator);
        games.MapPost("/import", ImportGameAsync);
        games.MapPost("/delete", DeleteGameAsync);

        var kiosks = app.MapGroup("/api/kiosks").WithTags("Kiosks");
        kiosks.RequireAuthorization(AppPolicies.Administrator);
        kiosks.MapPost("/import", ImportKioskAsync);
        kiosks.MapPost("/delete", DeleteKioskAsync);

        var pcs = app.MapGroup("/api/pcs").WithTags("Remote PCs");
        pcs.RequireAuthorization(AppPolicies.Administrator);
        pcs.MapPost("/{deviceId}/copy", CopyFromPcAsync);

        return app;
    }

    /// <summary>Per-PC outcome of a fan-out action; <see cref="Error"/> is null on success.</summary>
    public sealed record FanOutResultDto(string DeviceId, bool Success, string? Error);

    /// <summary>Per-target outcome of a copy-from-PC, including how many entries were imported.</summary>
    public sealed record CopyResultDto(string DeviceId, bool Success, int GamesImported, int KiosksImported, string? Error);

    /// <summary>Import fan-out request; null <see cref="DeviceIds"/> targets every registered PC. <see cref="AllowedRoles"/> is baked into the package on the machines.</summary>
    public sealed record ImportGamesRequest(IReadOnlyList<string>? DeviceIds, string? GameId, IReadOnlyList<string>? AllowedRoles);

    public sealed record DeleteGamesRequest(IReadOnlyList<string>? DeviceIds, string? GameId);

    public sealed record ImportKiosksRequest(IReadOnlyList<string>? DeviceIds, string? KioskId);

    public sealed record DeleteKiosksRequest(IReadOnlyList<string>? DeviceIds, string? KioskId);

    /// <summary>Copy request; null <see cref="TargetDeviceIds"/> targets every other registered PC.</summary>
    public sealed record CopyPcRequest(IReadOnlyList<string>? TargetDeviceIds);

    private static async Task<IResult> ImportGameAsync(
        ImportGamesRequest request,
        AppDbContext dbContext,
        TmsAgentClients agentClients,
        IGameCatalogue gameCatalogue,
        IPackageUrlProvider urlProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.GameId))
        {
            return Results.BadRequest(new { message = "GameId is required." });
        }

        var roles = OrchestrationHelpers.NormalizeRoles(request.AllowedRoles);
        if (roles.Count == 0)
        {
            return Results.BadRequest(new { message = "At least one role is required." });
        }

        // The roles are baked into the package on the machine and gate who may play it, so only
        // the well-known role names are accepted.
        var unknownRoles = roles.Except(AppRoles.All, StringComparer.OrdinalIgnoreCase).ToList();
        if (unknownRoles.Count > 0)
        {
            return Results.BadRequest(new { message = $"Unknown roles: {string.Join(", ", unknownRoles)}." });
        }

        var game = await OrchestrationHelpers.FindGameAsync(gameCatalogue, request.GameId, cancellationToken);
        if (game is null)
        {
            return Results.NotFound(new { message = $"Game '{request.GameId}' was not found in the catalogue." });
        }

        // The URL seam is a placeholder until URL production is decided (PLAN.md deferred item);
        // its NotImplementedException surfaces as a 500 ProblemDetails for now.
        var packageUrl = await urlProvider.GetPackageUrlAsync(game, cancellationToken);

        var gameJson = BuildGameJson(game, roles);
        return await FanOutAsync(request.DeviceIds, dbContext, cancellationToken, async pc =>
        {
            var import = new ImportGameRequest { GameJson = gameJson, PackageUrl = packageUrl };
            import.AllowedRoles.AddRange(roles);

            var response = await agentClients.For(pc).import_gameAsync(import, cancellationToken: cancellationToken);
            return new FanOutResultDto(pc.DeviceId, response.Code == ImportErrorCode.ImportOk, Describe(response.Code));
        });
    }

    private static async Task<IResult> DeleteGameAsync(
        DeleteGamesRequest request,
        AppDbContext dbContext,
        TmsAgentClients agentClients,
        IGameCatalogue gameCatalogue,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.GameId))
        {
            return Results.BadRequest(new { message = "GameId is required." });
        }

        // The machine matches the package by Id, but the JSON is rebuilt from the catalogue -
        // deleting a game that is no longer in the catalogue is not supported yet.
        var game = await OrchestrationHelpers.FindGameAsync(gameCatalogue, request.GameId, cancellationToken);
        if (game is null)
        {
            return Results.NotFound(new { message = $"Game '{request.GameId}' was not found in the catalogue." });
        }

        var gameJson = JsonSerializer.Serialize(game);
        return await FanOutAsync(request.DeviceIds, dbContext, cancellationToken, async pc =>
        {
            var response = await agentClients.For(pc).delete_gameAsync(
                new DeleteGameRequest { GameJson = gameJson },
                cancellationToken: cancellationToken);

            return new FanOutResultDto(pc.DeviceId, response.Code == DeleteErrorCode.DeleteOk, Describe(response.Code));
        });
    }

    private static async Task<IResult> ImportKioskAsync(
        ImportKiosksRequest request,
        AppDbContext dbContext,
        TmsAgentClients agentClients,
        IKioskCatalogue kioskCatalogue,
        IPackageUrlProvider urlProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.KioskId))
        {
            return Results.BadRequest(new { message = "KioskId is required." });
        }

        var kiosk = await OrchestrationHelpers.FindKioskAsync(kioskCatalogue, request.KioskId, cancellationToken);
        if (kiosk is null)
        {
            return Results.NotFound(new { message = $"Kiosk '{request.KioskId}' was not found in the catalogue." });
        }

        var kioskUrl = await urlProvider.GetKioskUrlAsync(kiosk, cancellationToken);
        return await FanOutAsync(request.DeviceIds, dbContext, cancellationToken, async pc =>
        {
            var response = await agentClients.For(pc).import_kioskAsync(
                new ImportKioskRequest { Kiosk = new GrpcKiosk { Id = kiosk.Id }, KioskUrl = kioskUrl },
                cancellationToken: cancellationToken);

            return new FanOutResultDto(pc.DeviceId, response.Code == ImportErrorCode.ImportOk, Describe(response.Code));
        });
    }

    private static async Task<IResult> DeleteKioskAsync(
        DeleteKiosksRequest request,
        AppDbContext dbContext,
        TmsAgentClients agentClients,
        IKioskCatalogue kioskCatalogue,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.KioskId))
        {
            return Results.BadRequest(new { message = "KioskId is required." });
        }

        var kiosk = await OrchestrationHelpers.FindKioskAsync(kioskCatalogue, request.KioskId, cancellationToken);
        if (kiosk is null)
        {
            return Results.NotFound(new { message = $"Kiosk '{request.KioskId}' was not found in the catalogue." });
        }

        return await FanOutAsync(request.DeviceIds, dbContext, cancellationToken, async pc =>
        {
            var response = await agentClients.For(pc).delete_kioskAsync(
                new DeleteKioskRequest { Kiosk = new GrpcKiosk { Id = kiosk.Id } },
                cancellationToken: cancellationToken);

            return new FanOutResultDto(pc.DeviceId, response.Code == DeleteErrorCode.DeleteOk, Describe(response.Code));
        });
    }

    private static async Task<IResult> CopyFromPcAsync(
        string deviceId,
        CopyPcRequest request,
        AppDbContext dbContext,
        TmsAgentClients agentClients,
        IPackageUrlProvider urlProvider,
        CancellationToken cancellationToken)
    {
        var source = await OrchestrationHelpers.FindPcAsync(dbContext, deviceId, cancellationToken);
        if (source is null)
        {
            return Results.NotFound();
        }

        var targetIds = OrchestrationHelpers.NormalizeDeviceIds(request.TargetDeviceIds);
        if (targetIds.Count == 0)
        {
            return Results.BadRequest(new { message = "At least one target device ID is required." });
        }

        // Copying a PC onto itself is a no-op; skip the source instead of erroring.
        targetIds = targetIds.Except([source.DeviceId]).ToList();

        ListMetaGameResponse sourceGames;
        ListMetaKioskResponse sourceKiosks;
        try
        {
            var sourceClient = agentClients.For(source);
            sourceGames = await sourceClient.list_meta_gameAsync(new EmptyProto(), cancellationToken: cancellationToken);
            sourceKiosks = await sourceClient.list_meta_kioskAsync(new EmptyProto(), cancellationToken: cancellationToken);
        }
        catch (RpcException ex)
        {
            return OrchestrationHelpers.Unreachable(source.DeviceId, ex);
        }

        // Verbatim, additive copy: each entry's JSON travels unchanged (baked-in roles included),
        // only the download URL is minted fresh. Entries already on a target are safe - import is
        // an upsert on the machine - and packages extra to a target are left alone.
        var warnings = new List<string>();
        var gameImports = new List<(string GameJson, string Url, IReadOnlyList<string> Roles)>();
        foreach (var entry in sourceGames.Entries)
        {
            var package = TryDeserialize<GamePackage>(entry.GameJson);
            if (package is null || string.IsNullOrWhiteSpace(package.Id))
            {
                warnings.Add($"Skipped a game entry with unparseable JSON from '{source.DeviceId}'.");
                continue;
            }

            var url = await urlProvider.GetPackageUrlAsync(package, cancellationToken);
            gameImports.Add((entry.GameJson, url, ExtractRoles(entry.GameJson)));
        }

        var kioskImports = new List<(GrpcKiosk Kiosk, string Url)>();
        foreach (var entry in sourceKiosks.Entries)
        {
            var url = await urlProvider.GetKioskUrlAsync(new Catalogue.Kiosk(entry.Kiosk.Id), cancellationToken);
            kioskImports.Add((entry.Kiosk, url));
        }

        var targets = await dbContext.RemotePcs
            .AsNoTracking()
            .Where(pc => targetIds.Contains(pc.DeviceId))
            .ToDictionaryAsync(pc => pc.DeviceId, cancellationToken);

        var results = new List<CopyResultDto>();
        foreach (var targetId in targetIds)
        {
            if (!targets.TryGetValue(targetId, out var target))
            {
                results.Add(new CopyResultDto(targetId, false, 0, 0, "Not registered."));
                continue;
            }

            var gamesImported = 0;
            var kiosksImported = 0;
            try
            {
                var targetClient = agentClients.For(target);

                foreach (var (gameJson, url, roles) in gameImports)
                {
                    var import = new ImportGameRequest { GameJson = gameJson, PackageUrl = url };
                    import.AllowedRoles.AddRange(roles);

                    var response = await targetClient.import_gameAsync(import, cancellationToken: cancellationToken);
                    if (response.Code == ImportErrorCode.ImportOk)
                    {
                        gamesImported++;
                    }
                }

                foreach (var (kiosk, url) in kioskImports)
                {
                    var response = await targetClient.import_kioskAsync(
                        new ImportKioskRequest { Kiosk = kiosk, KioskUrl = url },
                        cancellationToken: cancellationToken);

                    if (response.Code == ImportErrorCode.ImportOk)
                    {
                        kiosksImported++;
                    }
                }

                results.Add(new CopyResultDto(targetId, true, gamesImported, kiosksImported, null));
            }
            catch (RpcException ex)
            {
                results.Add(new CopyResultDto(targetId, false, gamesImported, kiosksImported, ex.Status.Detail));
            }
        }

        return Results.Ok(new { results, warnings });
    }

    private static async Task<IResult> FanOutAsync(
        IReadOnlyList<string>? deviceIds,
        AppDbContext dbContext,
        CancellationToken cancellationToken,
        Func<RemotePc, Task<FanOutResultDto>> action)
    {
        var normalized = OrchestrationHelpers.NormalizeDeviceIds(deviceIds);
        if (normalized.Count == 0)
        {
            return Results.BadRequest(new { message = "At least one device ID is required." });
        }

        var pcs = await dbContext.RemotePcs
            .AsNoTracking()
            .Where(pc => normalized.Contains(pc.DeviceId))
            .ToDictionaryAsync(pc => pc.DeviceId, cancellationToken);

        var results = new List<FanOutResultDto>();
        foreach (var deviceId in normalized)
        {
            if (!pcs.TryGetValue(deviceId, out var pc))
            {
                results.Add(new FanOutResultDto(deviceId, false, "Not registered."));
                continue;
            }

            try
            {
                results.Add(await action(pc));
            }
            catch (RpcException ex)
            {
                results.Add(new FanOutResultDto(deviceId, false, $"Unreachable: {ex.Status.Detail}"));
            }
        }

        return Results.Ok(results);
    }

    // Shared across all BuildGameJson calls; JsonSerializerOptions is thread-safe once in use.
    private static readonly JsonSerializerOptions GameJsonSerializerOptions = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>
    /// The wire format for game_json is the serialized GamePackage with the chosen roles baked in
    /// ("allowedRoles"). The catalogue record is expected to grow, and building via JsonNode keeps
    /// every future field flowing through automatically.
    /// </summary>
    private static string BuildGameJson(GamePackage game, IReadOnlyList<string> roles)
    {
        var node = JsonSerializer.SerializeToNode(game, GameJsonSerializerOptions) as JsonObject ?? [];
        node["allowedRoles"] = new JsonArray(roles.Select(role => (JsonNode?)role).ToArray());
        return node.ToJsonString();
    }

    /// <summary>
    /// Reads the roles baked into a game JSON (e.g. when copying between PCs). TMS-baked
    /// packages always carry them; the all-roles default only fires on foreign metadata and is
    /// temporary until the package metadata format is settled.
    /// </summary>
    private static IReadOnlyList<string> ExtractRoles(string gameJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(gameJson);
            if (doc.RootElement.TryGetProperty("allowedRoles", out var roles) &&
                roles.ValueKind == JsonValueKind.Array)
            {
                var parsed = roles.EnumerateArray()
                    .Where(e => e.ValueKind == JsonValueKind.String)
                    .Select(e => e.GetString()!)
                    .Where(r => !string.IsNullOrWhiteSpace(r))
                    .ToList();

                if (parsed.Count > 0)
                {
                    return parsed;
                }
            }
        }
        catch (JsonException)
        {
            // Handled by the caller's parse check; fall through to the default.
        }

        return AppRoles.All;
    }

    private static T? TryDeserialize<T>(string json) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Describe(ImportErrorCode code) => code switch
    {
        ImportErrorCode.ImportOk => null,
        ImportErrorCode.ImportUrlNotValid =>
            "URL_NOT_VALID: the presigned URL is stale or S3 is unreachable from the PC.",
        _ => $"Unexpected import error code '{code}'.",
    };

    private static string? Describe(DeleteErrorCode code) => code switch
    {
        DeleteErrorCode.DeleteOk => null,
        DeleteErrorCode.DeleteNotFound => "NOT_FOUND: the PC does not have this package.",
        _ => $"Unexpected delete error code '{code}'.",
    };
}
