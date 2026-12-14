using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using tms_backend.Auth;
using tms_backend.Chat;
using tms_backend.Data;
using tms_backend.Data.Entities;
using tms_backend.MCPTools.RAG;

namespace tms_backend.Endpoints;

/// <summary>
/// Chat assistant API (ChatUser policy): model info, archive resource tree, session/turn
/// lifecycle, document upload/download, and the SSE event stream per turn.
/// </summary>
internal static class ChatEndpoints
{
    /// <summary>Maps the <c>/api/chat</c> group; <see cref="ChatRequestException"/> is translated to its status/code here.</summary>
    public static IEndpointRouteBuilder MapChat(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/chat").WithTags("Chat").RequireAuthorization(AppPolicies.ChatUser);
        group.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (ChatRequestException e) { return e.ToResult(); }
        });
        group.MapGet("/model", (IOptions<ChatOptions> options) => new
        {
            options.Value.Model,
            options.Value.ContextWindow,
            options.Value.SupportsImages,
            acceptedDocumentTypes = RagDocumentTypes.Extensions,
            maxDocumentBytes = options.Value.MaxDocumentBytes,
        });
        group.MapGet("/resources", GetResourcesAsync);
        group.MapPost("/sessions", CreateSessionAsync);
        group.MapDelete("/conversations/{conversationId:guid}", DeleteConversationAsync);
        group.MapGet("/sessions/{sessionId:guid}", GetSessionAsync);
        group.MapDelete("/sessions/{sessionId:guid}", (Guid sessionId, ClaimsPrincipal user, ChatSessions sessions) =>
        {
            sessions.Delete(McpTokenEndpoints.UserId(user), sessionId);
            return Results.NoContent();
        });
        group.MapPost("/sessions/{sessionId:guid}/resources", AddResourcesAsync);
        group.MapPost("/sessions/{sessionId:guid}/documents", UploadAsync)
            .WithMetadata(new RequestSizeLimitAttribute(2_162_688));
        group.MapGet("/documents/{documentId:guid}", GetDocumentAsync);
        group.MapGet("/documents/{documentId:guid}/content", GetContentAsync);
        group.MapPost("/sessions/{sessionId:guid}/turns", StartTurn)
            .WithMetadata(new RequestSizeLimitAttribute(6_291_456));
        group.MapGet("/sessions/{sessionId:guid}/turns/{turnId:guid}/events", EventsAsync);
        group.MapPost("/sessions/{sessionId:guid}/turns/{turnId:guid}/cancel",
            (Guid sessionId, Guid turnId, ClaimsPrincipal user, ChatSessions sessions) =>
            {
                sessions.GetTurn(McpTokenEndpoints.UserId(user), sessionId, turnId).Cancel();
                return Results.Accepted(value: new { });
            });
        return app;
    }

    private sealed record SessionInput(Guid ConversationId, ChatResource[] Resources);
    private sealed record ResourceInput(ChatResource[] Resources);
    private static async Task<ResourceNode[]> GetResourcesAsync(string? search, string? parentKind, string? parentId,
        bool? descendants, ArchiveResourceTree archive, CancellationToken token)
    {
        try
        {
            return await archive.ListAsync(search, parentKind, parentId, descendants == true, token);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException ||
            e is OperationCanceledException && !token.IsCancellationRequested)
        {
            throw new ChatRequestException(502, "archive_unavailable", "Could not load the document tree from CollectiveAccess.");
        }
    }

    private static async Task<IResult> CreateSessionAsync(SessionInput input, ClaimsPrincipal user, ChatSessions sessions,
        ChatDocuments storage, AppDbContext db, CancellationToken token)
    {
        if (input.ConversationId == Guid.Empty)
            throw new ChatRequestException(400, "invalid_conversation", "A conversation ID is required.");
        var owner = McpTokenEndpoints.UserId(user);
        var resources = Validate(input.Resources);
        var session = await storage.MutateAsync(async () =>
        {
            await ChatDocuments.EnsureConversationOpenAsync(db, owner, input.ConversationId, token);
            await storage.QueueArchiveAsync(db, ChatResource.ArchiveIds(resources), retryFailed: true, token);
            return sessions.Create(owner, input.ConversationId, resources);
        }, token);
        var items = await StatusAsync(session, sessions.Resources(session), db, token);
        return Results.Created($"/api/chat/sessions/{session.Id}", new { sessionId = session.Id, items });
    }

    private static Task<IResult> DeleteConversationAsync(Guid conversationId, bool? deleteUploads, ClaimsPrincipal user,
        ChatSessions sessions, ChatDocuments storage, AppDbContext db, CancellationToken token) =>
        storage.MutateAsync<IResult>(async () =>
        {
            var owner = McpTokenEndpoints.UserId(user);
            if (!await db.ClosedChatConversations.AnyAsync(c => c.UserId == owner && c.ConversationId == conversationId, token))
                db.ClosedChatConversations.Add(new() { UserId = owner, ConversationId = conversationId });
            if (deleteUploads == true)
            {
                var uploads = await db.ChatDocuments.Where(d => d.UploaderId == owner && d.ConversationId == conversationId
                    && d.Origin == Data.Entities.ChatDocument.Upload && d.DeletedAt == null).ToArrayAsync(token);
                foreach (var document in uploads) document.DeletedAt = DateTimeOffset.UtcNow;
            }
            await db.SaveChangesAsync(CancellationToken.None);
            sessions.CloseConversation(owner, conversationId);
            return Results.Accepted(value: new { });
        }, token);

    private static async Task<IResult> GetSessionAsync(Guid sessionId, ClaimsPrincipal user, ChatSessions sessions,
        AppDbContext db, CancellationToken token)
    {
        var session = sessions.Get(McpTokenEndpoints.UserId(user), sessionId);
        var items = await StatusAsync(session, sessions.Resources(session), db, token);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> AddResourcesAsync(Guid sessionId, ResourceInput input, ClaimsPrincipal user,
        ChatSessions sessions, ChatDocuments storage, AppDbContext db, CancellationToken token)
    {
        var session = sessions.Get(McpTokenEndpoints.UserId(user), sessionId);
        var resources = Validate(input.Resources);
        var selected = await storage.MutateAsync(async () =>
        {
            await ChatDocuments.EnsureConversationOpenAsync(db, session.OwnerId, session.ConversationId, token);
            await storage.QueueArchiveAsync(db, ChatResource.ArchiveIds(resources), retryFailed: true, token);
            return sessions.Resources(session, resources);
        }, token);
        var items = await StatusAsync(session, selected, db, token);
        return Results.Json(new { items }, statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<ItemStatus[]> StatusAsync(ChatSession session, ChatResource[] resources, AppDbContext db,
        CancellationToken token)
    {
        var archiveIds = ChatResource.ArchiveIds(resources);
        var archive = archiveIds.Length == 0 ? [] : await db.ChatDocuments.AsNoTracking()
            .Where(d => d.DeletedAt == null && d.ArchiveObjectId.HasValue && archiveIds.Contains(d.ArchiveObjectId.Value))
            .Select(d => new { Id = d.ArchiveObjectId!.Value, d.Status, d.Error }).ToArrayAsync(token);
        var statuses = archive.ToDictionary(d => d.Id);
        var resourceItems = resources.Select(resource =>
        {
            var key = $"{resource.Kind}:{resource.Id}";
            return resource.ArchiveObjectId is { } id && statuses.TryGetValue(id, out var item)
                ? new ItemStatus(key, item.Status, item.Error)
                : new ItemStatus(key, ChatDocument.Failed, "Archive resource is unavailable.");
        });
        var documents = await db.ChatDocuments.AsNoTracking()
            .Where(d => d.DeletedAt == null && d.UploaderId == session.OwnerId && d.ConversationId == session.ConversationId)
            .Select(d => new ItemStatus(d.Id.ToString(), d.Status, d.Error)).ToArrayAsync(token);
        return [.. resourceItems, .. documents];
    }

    private static async Task<IResult> UploadAsync(Guid sessionId, HttpContext http, ChatSessions sessions,
        ChatDocuments storage, AppDbContext db, CancellationToken token)
    {
        var session = sessions.Get(McpTokenEndpoints.UserId(http.User), sessionId);
        IFormCollection form;
        try
        {
            if (!http.Request.HasFormContentType)
                throw new InvalidDataException();
            form = await http.Request.ReadFormAsync(token);
        }
        catch (InvalidDataException)
        {
            throw new ChatRequestException(400, "invalid_upload", "Send a multipart request with one file.");
        }
        var file = form.Files.GetFile("file");
        if (form.Files.Count != 1 || file is null)
            throw new ChatRequestException(400, "invalid_upload", "Send a multipart request with one file.");
        sessions.Get(session.OwnerId, sessionId);
        var document = await storage.AcceptAsync(db, session.OwnerId, session.ConversationId, file, token);
        return Results.Accepted($"/api/chat/documents/{document.Id}", new { documentId = document.Id, document.Status });
    }

    private static async Task<IResult> GetDocumentAsync(Guid documentId, HttpContext http, AppDbContext db, CancellationToken token)
    {
        var document = await db.ChatDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId && d.DeletedAt == null, token)
            ?? throw MissingDocument();
        http.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(new
        {
            documentId = document.Id, document.Title, document.MediaType, document.OriginalFilename,
            document.Origin, document.Status, document.Error,
        });
    }

    private static async Task<IResult> GetContentAsync(Guid documentId, HttpContext http, AppDbContext db,
        ChatDocuments storage, CancellationToken token)
    {
        var document = await db.ChatDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId && d.DeletedAt == null, token)
            ?? throw MissingDocument();
        var path = storage.ResolvePath(document.Id);
        if (!File.Exists(path)) throw MissingDocument();
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(path, document.MediaType, document.OriginalFilename, enableRangeProcessing: true);
    }

    private static async Task<IResult> StartTurn(Guid sessionId, ClaimsPrincipal user, HttpRequest request, JsonElement body,
        ChatSessions sessions, ChatDocuments storage, AppDbContext db, IOptions<ChatOptions> options, CancellationToken token)
    {
        var owner = McpTokenEndpoints.UserId(user);
        var session = sessions.Get(owner, sessionId);
        if (!Guid.TryParse(request.Headers["Idempotency-Key"], out var key) || key == Guid.Empty)
            throw new ChatRequestException(400, "invalid_idempotency_key", "An Idempotency-Key UUID is required.");
        var input = ChatInput.Parse(body, options.Value.SupportsImages);
        if (input.ArchiveObjectIds.Length > 0)
        {
            await storage.MutateAsync(async () =>
            {
                await ChatDocuments.EnsureConversationOpenAsync(db, owner, session.ConversationId, token);
                await storage.QueueArchiveAsync(db, input.ArchiveObjectIds, retryFailed: false, token);
                return true;
            }, token);
        }
        var turn = sessions.Start(owner, sessionId, key, input, ChatInput.Fingerprint(body));
        return Results.Accepted($"/api/chat/sessions/{sessionId}/turns/{turn.Id}/events", new { turnId = turn.Id });
    }

    private static async Task EventsAsync(Guid sessionId, Guid turnId, int? after, HttpContext http,
        ChatSessions sessions, CancellationToken token)
    {
        var turn = sessions.GetTurn(McpTokenEndpoints.UserId(http.User), sessionId, turnId);
        var cursor = Math.Max(after ?? 0, 0);
        var response = http.Response;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache, no-transform";
        response.Headers["X-Accel-Buffering"] = "no";
        http.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        await response.StartAsync(token);
        try
        {
            while (!token.IsCancellationRequested)
            {
                var (events, finished, changed) = turn.Read(cursor);
                foreach (var item in events)
                {
                    var seq = (++cursor).ToString(CultureInfo.InvariantCulture);
                    await response.WriteAsync($"id: {seq}\nevent: {item.Name}\ndata: {item.Data}\n\n", token);
                }
                await response.Body.FlushAsync(token);
                if (finished) break;
                try { await changed.WaitAsync(TimeSpan.FromSeconds(15), token); }
                catch (TimeoutException)
                {
                    await response.WriteAsync(": keep-alive\n\n", token);
                    await response.Body.FlushAsync(token);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private static ChatResource[] Validate(ChatResource[]? resources)
    {
        if (resources == null || resources.Length > 200 || resources.Any(r => r == null
            || r.Kind is not ("work" or "workVersion" or "paratext" or ChatResource.DigitalObjectKind)
            || string.IsNullOrWhiteSpace(r.Id) || r.Id.Length > 100
            || r.Kind == ChatResource.DigitalObjectKind && !ChatResource.TryParseDigitalObjectId(r.Id, out _)))
            throw new ChatRequestException(400, "invalid_resources", "Resource selections are invalid.");
        return resources;
    }

    private static ChatRequestException MissingDocument() =>
        new(404, "document_not_found", "Document not found.");
}
