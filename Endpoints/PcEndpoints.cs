using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using tms_backend.Auth;
using tms_backend.Data;
using tms_backend.Data.Entities;
using tms_backend.Grpc;

namespace tms_backend.Endpoints;

/// <summary>Configuration for machine registration, bound from the <c>PcRegistration</c> section.</summary>
public sealed class PcRegistrationOptions
{
    public const string SectionName = "PcRegistration";

    /// <summary>Shared secret authenticating registering machines; one secret for all remote PCs.</summary>
    [Required]
    [MinLength(32)]
    public string Secret { get; set; } = string.Empty;
}

/// <summary>
/// Remote PC management. <c>POST /api/pcs/register</c> is called by the machines themselves
/// (shared secret in the X-Registration-Secret header - machines never hold a JWT); everything
/// else is admin-only housekeeping.
/// </summary>
public static class PcEndpoints
{
    /// <summary>Maps <c>POST /api/pcs/register</c> (anonymous, shared-secret) plus the admin-only list/delete endpoints.</summary>
    public static IEndpointRouteBuilder MapPcEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/pcs").WithTags("Remote PCs");

        group.MapPost("/register", RegisterAsync).AllowAnonymous();

        group.RequireAuthorization(AppPolicies.Administrator);
        group.MapGet("/", ListAsync);
        group.MapDelete("/{deviceId}", DeleteAsync);

        return app;
    }

    /// <summary>Registration payload from the machine; only the device ID is taken from it — the IP comes from the connection.</summary>
    public sealed record RegisterPcRequest(string? DeviceId);

    /// <summary>Public view of a registered PC.</summary>
    public sealed record RemotePcDto(Guid Id, string DeviceId, string RegisteredIp, DateTimeOffset RegisteredAt);

    private static async Task<IResult> RegisterAsync(
        RegisterPcRequest request,
        HttpContext httpContext,
        [FromHeader(Name = "X-Registration-Secret")] string? registrationSecret,
        IOptions<PcRegistrationOptions> options,
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        // Constant-time compare so the shared secret cannot be recovered through timing.
        var expected = Encoding.UTF8.GetBytes(options.Value.Secret);
        var provided = Encoding.UTF8.GetBytes(registrationSecret ?? string.Empty);
        if (!CryptographicOperations.FixedTimeEquals(expected, provided))
        {
            return Results.Unauthorized();
        }

        var deviceId = NormalizeDeviceId(request.DeviceId);
        if (deviceId.Length == 0)
        {
            return Results.BadRequest(new { message = "DeviceId is required." });
        }

        // The RPC address is where the request came from - never a client-supplied payload value.
        var remoteIp = httpContext.Connection.RemoteIpAddress;
        if (remoteIp is null)
        {
            return Results.BadRequest(new { message = "Could not determine the source IP of the request." });
        }

        // Fail-fast on duplicates: the registering machine is expected to hard-fail and prompt an
        // admin to resolve the conflict. No upsert - silent takeover hides errors.
        if (await dbContext.RemotePcs.AnyAsync(pc => pc.DeviceId == deviceId, cancellationToken))
        {
            return Results.Conflict(new { message = $"A PC with device ID '{deviceId}' is already registered." });
        }

        var pc = new RemotePc
        {
            DeviceId = deviceId,
            RegisteredIp = remoteIp,
            RegisteredAt = DateTimeOffset.UtcNow,
        };

        dbContext.RemotePcs.Add(pc);
        await dbContext.SaveChangesAsync(cancellationToken);

        return Results.Created($"/api/pcs/{pc.DeviceId}", ToDto(pc));
    }

    private static async Task<IResult> ListAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        var pcs = await dbContext.RemotePcs
            .AsNoTracking()
            .OrderBy(pc => pc.DeviceId)
            .ToListAsync(cancellationToken);

        return Results.Ok(pcs.Select(ToDto));
    }

    private static async Task<IResult> DeleteAsync(
        string deviceId,
        AppDbContext dbContext,
        GrpcChannelFactory channelFactory,
        CancellationToken cancellationToken)
    {
        var normalized = NormalizeDeviceId(deviceId);
        var pc = await dbContext.RemotePcs.SingleOrDefaultAsync(pc => pc.DeviceId == normalized, cancellationToken);
        if (pc is null)
        {
            return Results.NotFound();
        }

        dbContext.RemotePcs.Remove(pc);
        await dbContext.SaveChangesAsync(cancellationToken);

        // Drop the cached channel so a later re-registration from a different IP dials fresh.
        channelFactory.Invalidate(normalized);

        return Results.NoContent();
    }

    private static string NormalizeDeviceId(string? deviceId) => deviceId?.Trim().ToLowerInvariant() ?? string.Empty;

    private static RemotePcDto ToDto(RemotePc pc) =>
        new(pc.Id, pc.DeviceId, pc.RegisteredIp.ToString(), pc.RegisteredAt);
}
