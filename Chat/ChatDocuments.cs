using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using tms_backend.Data;
using tms_backend.Data.Entities;
using tms_backend.MCPTools.RAG;

namespace tms_backend.Chat;

/// <summary>
/// Stores and queues chat documents: resolves on-disk paths under the data directory, accepts
/// uploads atomically (staging file + move), and enforces the stored-document capacity. All
/// mutations that touch the queue run under <see cref="MutateAsync"/>.
/// </summary>
internal sealed class ChatDocuments(IOptions<ChatOptions> options, IWebHostEnvironment environment)
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly SemaphoreSlim _intake = new(1);
    public const string PendingArchiveMediaType = "application/octet-stream";

    public string ResolvePath(Guid id) =>
        Path.Combine(Path.GetFullPath(options.Value.DataDirectory, environment.ContentRootPath),
            "originals", id.ToString("N"));

    public static async Task EnsureConversationOpenAsync(AppDbContext db, Guid ownerId, Guid conversationId,
        CancellationToken token)
    {
        if (await db.ClosedChatConversations.AnyAsync(c => c.UserId == ownerId && c.ConversationId == conversationId, token))
            throw new ChatRequestException(404, "conversation_not_found", "Chat conversation not found.");
    }

    public async Task<T> MutateAsync<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await _intake.WaitAsync(token);
        try { return await operation(); }
        finally { _intake.Release(); }
    }

    public async Task QueueArchiveAsync(AppDbContext db, int[] archiveIds, bool retryFailed, CancellationToken token)
    {
        if (archiveIds.Length == 0) return;

        var existing = await db.ChatDocuments.Where(d => d.ArchiveObjectId.HasValue &&
            archiveIds.Contains(d.ArchiveObjectId.Value)).ToDictionaryAsync(d => d.ArchiveObjectId!.Value, token);
        var missing = archiveIds.Where(id => !existing.ContainsKey(id)).ToArray();
        var retries = retryFailed
            ? existing.Values.Where(d => d.DeletedAt == null && d.Status == ChatDocument.Failed).ToArray()
            : [];
        var slots = missing.Length + retries.Count(d => d.MediaType == PendingArchiveMediaType);
        if (slots > 0 && slots + await CountStoredDocumentsAsync(db, token) > options.Value.MaxStoredDocuments)
            throw new ChatRequestException(503, "document_capacity", "Document storage is full.");

        foreach (var id in missing)
        {
            var name = "Digital Object " + id.ToString(CultureInfo.InvariantCulture);
            db.ChatDocuments.Add(new()
            {
                Id = Guid.NewGuid(),
                ArchiveObjectId = id,
                OriginalFilename = name,
                NormalizedFilename = name.ToUpperInvariant(),
                MediaType = PendingArchiveMediaType,
                Origin = ChatDocument.Archive,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }
        foreach (var document in retries)
        {
            document.Status = ChatDocument.Processing;
            document.Error = null;
        }
        await db.SaveChangesAsync(token);
    }

    private static Task<int> CountStoredDocumentsAsync(AppDbContext db, CancellationToken token) =>
        db.ChatDocuments.CountAsync(d => d.OriginalRemovedAt == null &&
            (d.ArchiveObjectId == null || d.MediaType != PendingArchiveMediaType || d.Status != ChatDocument.Failed), token);

    public async Task<ChatDocument> AcceptAsync(AppDbContext db, Guid ownerId, Guid conversationId,
        IFormFile file, CancellationToken token)
    {
        var filename = Path.GetFileName(file.FileName.Replace('\\', '/')).Trim();
        var mediaType = RagDocumentTypes.MediaTypeFor(filename) ??
            throw new ChatRequestException(415, "unsupported_document",
                $"Supported document types: {string.Join(", ", RagDocumentTypes.Extensions)}.");
        if (filename.Length > 255 || filename.Any(char.IsControl))
            throw new ChatRequestException(400, "invalid_filename", "The filename is invalid.");
        if (file.Length == 0 || file.Length > options.Value.MaxDocumentBytes)
            throw new ChatRequestException(400, "invalid_document_size", "The file is empty or exceeds the upload limit.");

        using var content = new MemoryStream((int)file.Length);
        await file.CopyToAsync(content, token);
        if (mediaType is "text/plain" or "text/markdown")
        {
            try
            {
                var text = Utf8.GetString(content.GetBuffer(), 0, (int)content.Length);
                if (text.Contains('\0') || string.IsNullOrWhiteSpace(text.TrimStart('\uFEFF')))
                    throw new DecoderFallbackException();
            }
            catch (DecoderFallbackException)
            {
                throw new ChatRequestException(400, "invalid_document", "The file must contain UTF-8 text.");
            }
        }

        return await MutateAsync(async () =>
        {
            await EnsureConversationOpenAsync(db, ownerId, conversationId, token);
            if (await CountStoredDocumentsAsync(db, token) >= options.Value.MaxStoredDocuments)
                throw new ChatRequestException(503, "document_capacity", "Document storage is full.");
            var document = new ChatDocument
            {
                Id = Guid.NewGuid(),
                OriginalFilename = filename,
                NormalizedFilename = filename.ToUpperInvariant(),
                MediaType = mediaType,
                Origin = ChatDocument.Upload,
                UploaderId = ownerId,
                ConversationId = conversationId,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            var path = ResolvePath(document.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var staging = path + ".tmp";
            try
            {
                await using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    bufferSize: 8192, FileOptions.Asynchronous))
                {
                    content.Position = 0;
                    await content.CopyToAsync(output, token);
                    output.Flush(flushToDisk: true);
                }
                File.Move(staging, path);
            }
            finally
            {
                File.Delete(staging);
            }

            // Once the original is in place, finish accepting the upload even if the client disconnects.
            db.ChatDocuments.Add(document);
            await db.SaveChangesAsync(CancellationToken.None);
            return document;
        }, token);
    }
}

/// <summary>
/// Background worker that drains the document queue (archive downloads + RAG indexing, oldest
/// first) and physically removes soft-deleted documents, rebuilding the index before publish.
/// </summary>
internal sealed class DocumentIndexingService(IServiceScopeFactory scopeFactory, RagWorker rag,
    ChatDocuments files, ArchiveFiles archive, ILogger<DocumentIndexingService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RemoveDocumentsAsync(stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "Could not complete document removal");
            }
            try
            {
                if (await IndexNextAsync(stoppingToken)) continue;
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "Could not process the document queue");
            }
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    private async Task<bool> IndexNextAsync(CancellationToken token)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var document = await db.ChatDocuments.Where(d => d.DeletedAt == null && d.Status == ChatDocument.Processing)
            .OrderBy(d => d.CreatedAt).FirstOrDefaultAsync(token);
        if (document is null) return false;

        try
        {
            if (document.ArchiveObjectId.HasValue)
            {
                await archive.DownloadAsync(document, token);
                await db.SaveChangesAsync(token);
            }
            var result = await rag.RunAsync(new { operation = "index", document = Job(document) }, token);
            document.Status = result.Indexed > 0 ? ChatDocument.Ready : ChatDocument.Failed;
            document.Error = result.Indexed > 0 ? null : "The document has no searchable text.";
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            if (document.ArchiveObjectId.HasValue)
                logger.LogWarning("Archive ingestion failed for document {DocumentId} with {ErrorType}", document.Id, e.GetType().Name);
            else
                logger.LogWarning(e, "Indexing failed for document {DocumentId}", document.Id);
            document.Status = ChatDocument.Failed;
            document.Error = e is ArchiveFileException ? e.Message : document.ArchiveObjectId.HasValue
                ? "The Digital Object could not be downloaded or indexed." : "Document indexing failed.";
        }
        await db.SaveChangesAsync(token);
        return true;
    }

    private async Task RemoveDocumentsAsync(CancellationToken token)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var pending = db.ChatDocuments.Where(d => d.DeletedAt != null && d.RemovedAt == null);
        var batch = await pending.OrderBy(d => d.Id).ToArrayAsync(token);
        if (batch.Length == 0) return;

        foreach (var document in batch.Where(d => d.OriginalRemovedAt == null))
        {
            var path = files.ResolvePath(document.Id);
            File.Delete(path);
            File.Delete(path + ".tmp");
            document.OriginalRemovedAt = DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync(token);

        // Ingestion and rebuild share this background service. Accepted uploads remain queued until
        // the rebuild finishes; newly accepted deletions invalidate the snapshot before publication.
        var ready = await db.ChatDocuments.AsNoTracking()
            .Where(d => d.DeletedAt == null && d.Status == ChatDocument.Ready).ToArrayAsync(token);
        var expected = batch.Select(d => d.Id).ToArray();
        await rag.RebuildAsync(ready.Select(Job).ToArray(), async publish =>
        {
            return await files.MutateAsync(async () =>
            {
                var current = await pending.OrderBy(d => d.Id).Select(d => d.Id).ToArrayAsync(token);
                if (!current.SequenceEqual(expected)) return false;
                publish();
                foreach (var document in batch) document.RemovedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(token);
                return true;
            }, token);
        }, token);
    }

    private RagIndexDocument Job(ChatDocument document) =>
        new(document.Id, document.Origin, files.ResolvePath(document.Id), document.MediaType);
}
