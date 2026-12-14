using System.Diagnostics;
using System.Text.Json;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using tms_backend.Auth;
using tms_backend.Data;
using tms_backend.Data.Entities;
using tms_backend.Grpc;
using EmptyProto = Google.Protobuf.WellKnownTypes.Empty;

namespace tms_backend.Endpoints;

/// <summary>
/// Admin-only per-PC views: liveness (parallel ping of every registered PC) and live
/// package/kiosk state reported by the machines themselves.
/// </summary>
public static class PcStateEndpoints
{
    private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Maps the admin-only per-PC views: <c>GET /api/pcs/health</c>, <c>/{deviceId}/games</c>, <c>/{deviceId}/kiosks</c>.</summary>
    public static IEndpointRouteBuilder MapPcStateEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/pcs").WithTags("Remote PCs");
        group.RequireAuthorization(AppPolicies.Administrator);

        group.MapGet("/health", PingAllAsync);
        group.MapGet("/{deviceId}/games", ListPcGamesAsync);
        group.MapGet("/{deviceId}/kiosks", ListPcKiosksAsync);

        return app;
    }

    /// <summary>Liveness of one PC from a parallel ping; <see cref="LatencyMs"/> is null when offline.</summary>
    public sealed record PcHealthDto(string DeviceId, bool Online, int? LatencyMs);

    /// <summary>Download/install state of a package as reported by the PC.</summary>
    public sealed record PackageStateDto(string Kind, int? ProgressPercent);

    /// <summary>One game on a PC; <see cref="GameJson"/> is the verbatim wire format baked on the machine.</summary>
    public sealed record PcGameDto(string? Id, string? Name, string GameJson, PackageStateDto State);

    public sealed record PcKioskDto(string Id, PackageStateDto State);

    private static async Task<IResult> PingAllAsync(
        AppDbContext dbContext,
        TmsAgentClients agentClients,
        CancellationToken cancellationToken)
    {
        var pcs = await dbContext.RemotePcs
            .AsNoTracking()
            .OrderBy(pc => pc.DeviceId)
            .ToListAsync(cancellationToken);

        var results = await Task.WhenAll(pcs.Select(pc => PingAsync(agentClients, pc, cancellationToken)));
        return Results.Ok(results);
    }

    private static async Task<PcHealthDto> PingAsync(
        TmsAgentClients agentClients,
        RemotePc pc,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await agentClients.For(pc).pingAsync(
                new EmptyProto(),
                deadline: DateTime.UtcNow + PingTimeout,
                cancellationToken: cancellationToken);

            return new PcHealthDto(pc.DeviceId, true, (int)stopwatch.Elapsed.TotalMilliseconds);
        }
        catch (RpcException)
        {
            return new PcHealthDto(pc.DeviceId, false, null);
        }
    }

    private static async Task<IResult> ListPcGamesAsync(
        string deviceId,
        AppDbContext dbContext,
        TmsAgentClients agentClients,
        CancellationToken cancellationToken)
    {
        var pc = await OrchestrationHelpers.FindPcAsync(dbContext, deviceId, cancellationToken);
        if (pc is null)
        {
            return Results.NotFound();
        }

        try
        {
            var response = await agentClients.For(pc)
                .list_meta_gameAsync(new EmptyProto(), cancellationToken: cancellationToken);

            var games = response.Entries.Select(e => new PcGameDto(
                Id: ReadJsonField(e.GameJson, "id"),
                Name: ReadJsonField(e.GameJson, "name"),
                GameJson: e.GameJson,
                State: ToDto(e.State)));

            return Results.Ok(games);
        }
        catch (RpcException ex)
        {
            return OrchestrationHelpers.Unreachable(pc.DeviceId, ex);
        }
    }

    private static async Task<IResult> ListPcKiosksAsync(
        string deviceId,
        AppDbContext dbContext,
        TmsAgentClients agentClients,
        CancellationToken cancellationToken)
    {
        var pc = await OrchestrationHelpers.FindPcAsync(dbContext, deviceId, cancellationToken);
        if (pc is null)
        {
            return Results.NotFound();
        }

        try
        {
            var response = await agentClients.For(pc)
                .list_meta_kioskAsync(new EmptyProto(), cancellationToken: cancellationToken);

            var kiosks = response.Entries.Select(e => new PcKioskDto(e.Kiosk.Id, ToDto(e.State)));
            return Results.Ok(kiosks);
        }
        catch (RpcException ex)
        {
            return OrchestrationHelpers.Unreachable(pc.DeviceId, ex);
        }
    }

    private static string? ReadJsonField(string json, string propertyName)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(propertyName, out var value) &&
                   value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static PackageStateDto ToDto(PackageState state) =>
        new(state.Kind.ToString(), state.HasProgressPercent ? state.ProgressPercent : null);

    private static PackageStateDto ToDto(KioskState state) =>
        new(state.Kind.ToString(), state.HasProgressPercent ? state.ProgressPercent : null);
}
