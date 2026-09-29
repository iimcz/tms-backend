using Microsoft.EntityFrameworkCore;
using tms_backend.Auth;
using tms_backend.Data;
using tms_backend.Data.Entities;

namespace tms_backend.Endpoints;

/// <summary>
/// Admin-only management of package publication statuses. Packages themselves (content,
/// artifacts) are produced by the external packaging system - these endpoints only manage
/// whether a given package is visible or hidden.
/// </summary>
public static class PackageEndpoints
{
    public static IEndpointRouteBuilder MapPackageEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/packages").WithTags("Packages");
        group.RequireAuthorization(AppPolicies.Administrator);

        group.MapGet("/", ListAsync);
        group.MapGet("/{packageId}", GetAsync);
        group.MapPut("/{packageId}/status", SetStatusAsync);
        group.MapDelete("/{packageId}", DeleteAsync);

        return app;
    }

    public sealed record SetPublicationStatusRequest(PublicationStatus Status);

    public sealed record PackagePublicationStatusDto(Guid Id, string PackageId, PublicationStatus Status, DateTimeOffset UpdatedAt);

    private static async Task<IResult> ListAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        var statuses = await dbContext.PackagePublicationStatuses
            .OrderBy(p => p.PackageId)
            .Select(p => ToDto(p))
            .ToListAsync(cancellationToken);

        return Results.Ok(statuses);
    }

    private static async Task<IResult> GetAsync(
        string packageId,
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var status = await dbContext.PackagePublicationStatuses
            .SingleOrDefaultAsync(p => p.PackageId == packageId, cancellationToken);

        return status is null ? Results.NotFound() : Results.Ok(ToDto(status));
    }

    private static async Task<IResult> SetStatusAsync(
        string packageId,
        SetPublicationStatusRequest request,
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var existing = await dbContext.PackagePublicationStatuses
            .SingleOrDefaultAsync(p => p.PackageId == packageId, cancellationToken);

        if (existing is null)
        {
            // Packages arrive from the external packaging system; create the record on first touch.
            var created = new PackagePublicationStatus
            {
                PackageId = packageId,
                Status = request.Status,
                UpdatedAt = DateTimeOffset.UtcNow,
            };

            dbContext.PackagePublicationStatuses.Add(created);
            await dbContext.SaveChangesAsync(cancellationToken);

            return Results.Created($"/api/packages/{Uri.EscapeDataString(packageId)}", ToDto(created));
        }

        existing.Status = request.Status;
        existing.UpdatedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        return Results.Ok(ToDto(existing));
    }

    private static async Task<IResult> DeleteAsync(
        string packageId,
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var existing = await dbContext.PackagePublicationStatuses
            .SingleOrDefaultAsync(p => p.PackageId == packageId, cancellationToken);

        if (existing is null)
        {
            return Results.NotFound();
        }

        dbContext.PackagePublicationStatuses.Remove(existing);
        await dbContext.SaveChangesAsync(cancellationToken);

        return Results.NoContent();
    }

    private static PackagePublicationStatusDto ToDto(PackagePublicationStatus status) =>
        new(status.Id, status.PackageId, status.Status, status.UpdatedAt);
}
