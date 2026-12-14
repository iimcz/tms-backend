using Microsoft.EntityFrameworkCore;
using tms_backend.Auth;
using tms_backend.Chat;
using tms_backend.Data;
using tms_backend.Data.Entities;

namespace tms_backend.Endpoints;

/// <summary>Admin housekeeping for user uploads: list all uploads across users and force-delete one.</summary>
internal static class UploadAdminEndpoints
{
    /// <summary>Maps the admin-only <c>/api/admin/uploads</c> list/delete endpoints.</summary>
    public static void MapUploadAdmin(this IEndpointRouteBuilder app)
    {
        var endpoints = app.MapGroup("/api/admin/uploads").WithTags("Chat").RequireAuthorization(AppPolicies.Administrator);
        endpoints.MapGet("", ListAsync);
        endpoints.MapDelete("/{documentId:guid}", DeleteAsync);
    }

    private static async Task<IResult> ListAsync(AppDbContext db, CancellationToken token) =>
        Results.Ok(await (from document in db.ChatDocuments.AsNoTracking()
            where document.Origin == ChatDocument.Upload
            join user in db.Users.AsNoTracking() on document.UploaderId equals (Guid?)user.Id into owners
            from owner in owners.DefaultIfEmpty()
            orderby document.CreatedAt descending
            select new
            {
                documentId = document.Id, document.OriginalFilename, document.UploaderId, uploader = owner.UserName,
                document.ConversationId, document.CreatedAt, document.Error,
                status = document.RemovedAt != null ? "removed" : document.DeletedAt != null ? "removing" : document.Status,
            }).ToArrayAsync(token));

    private static Task<IResult> DeleteAsync(Guid documentId, ChatDocuments storage, AppDbContext db,
        CancellationToken token) =>
        storage.MutateAsync<IResult>(async () =>
        {
            var document = await db.ChatDocuments.SingleOrDefaultAsync(
                d => d.Id == documentId && d.Origin == ChatDocument.Upload, token);
            if (document is null)
                return Results.NotFound(new { code = "document_not_found", message = "Document not found." });
            if (document.DeletedAt == null)
            {
                document.DeletedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(CancellationToken.None);
            }
            return Results.Accepted(value: new { });
        }, token);
}
