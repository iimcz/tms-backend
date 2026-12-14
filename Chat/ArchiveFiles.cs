using System.Buffers;
using Microsoft.Extensions.Options;
using Minio;
using Minio.DataModel.Args;
using tms_backend.Catalogue.CollectiveAccess;
using tms_backend.Catalogue.CollectiveAccess.Models;
using tms_backend.Data.Entities;
using tms_backend.MCPTools.RAG;

namespace tms_backend.Chat;

/// <summary>Failure downloading or validating an archive digital object; the message is user-safe.</summary>
internal sealed class ArchiveFileException(string message) : Exception(message);

/// <summary>Downloads CollectiveAccess digital objects from S3 into the local chat data directory.</summary>
internal sealed class ArchiveFiles(ItemClient catalogue, [FromKeyedServices("RemoteStorage")] IMinioClient minio,
    IOptions<RemoteStorageOptions> storage, IOptions<ChatOptions> options, ChatDocuments files)
{
    public async Task DownloadAsync(ChatDocument document, CancellationToken stoppingToken)
    {
        var path = files.ResolvePath(document.Id);
        if (document.MediaType != ChatDocuments.PendingArchiveMediaType && File.Exists(path)) return;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.WorkerTimeoutSeconds));
        var token = timeout.Token;
        var id = document.ArchiveObjectId!.Value;
        var record = await catalogue.GetDigitalObjectAsync(id, token);
        if (record?.Id != id) throw new ArchiveFileException("The Digital Object could not be found in CollectiveAccess.");

        var settings = storage.Value;
        var folder = record.ObjectType switch
        {
            "game_artifact" => settings.ArtefactFolder,
            "playable_object" => settings.PlayableFolder,
            "modification" => settings.ModificationFolder,
            "unplayable_paratext" or "unplayable_paratexts" => settings.ParatextFolder,
            _ => throw new ArchiveFileException("The Digital Object has an unknown storage type."),
        };
        var objectId = record.Bundles.GetOptionalBundleValue(BundleCodes.ObjectRepoObjectId);
        if (string.IsNullOrWhiteSpace(objectId)) throw new ArchiveFileException("The Digital Object has no stored file.");
        if (objectId is "." or ".." || objectId.Contains('/') || objectId.Contains('\\') || objectId.Any(char.IsControl))
            throw new ArchiveFileException("The Digital Object has an invalid storage key.");

        var filename = record.Filename;
        if (filename.Length == 0) filename = Path.GetFileName(objectId.Replace('\\', '/'));
        if (filename.Length > 255 || filename.Any(char.IsControl))
            throw new ArchiveFileException("The Digital Object has an invalid filename.");
        var mediaType = RagDocumentTypes.MediaTypeFor(filename) ??
            throw new ArchiveFileException("RAG supports text, PDF, DOCX, HTML, and XLSX files.");

        var key = $"{folder.TrimEnd('/')}/{objectId}";
        var maxBytes = options.Value.MaxArchiveDocumentBytes;
        var stat = await minio.StatObjectAsync(new StatObjectArgs().WithBucket(settings.DigitalObjectBucket)
            .WithObject(key), token);
        if (stat.Size <= 0 || stat.Size > maxBytes) throw InvalidSize();

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var staging = path + ".tmp";
        try
        {
            var args = new GetObjectArgs().WithBucket(settings.DigitalObjectBucket).WithObject(key)
                .WithCallbackStream(async (input, cancellation) =>
                {
                    await using var output = new FileStream(staging, FileMode.Create, FileAccess.Write, FileShare.None,
                        bufferSize: 81920, FileOptions.Asynchronous);
                    await CopyAsync(input, output, maxBytes, cancellation);
                    output.Flush(flushToDisk: true);
                });
            await minio.GetObjectAsync(args, token);
            if (new FileInfo(staging).Length != stat.Size)
                throw new ArchiveFileException("The Digital Object changed during download. Select it again to retry.");
            File.Move(staging, path, overwrite: true);
        }
        finally
        {
            File.Delete(staging);
        }

        document.OriginalFilename = filename;
        document.NormalizedFilename = filename.ToUpperInvariant();
        document.MediaType = mediaType;
    }

    private static async Task CopyAsync(Stream input, Stream output, int maxBytes, CancellationToken token)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long total = 0;
            int read;
            while ((read = await input.ReadAsync(buffer.AsMemory(), token)) != 0)
            {
                total += read;
                if (total > maxBytes) throw InvalidSize();
                await output.WriteAsync(buffer.AsMemory(0, read), token);
            }
            if (total == 0) throw InvalidSize();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static ArchiveFileException InvalidSize() =>
        new("The Digital Object file is empty or exceeds the archive indexing size limit.");
}
