using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using tms_backend.Data;
using tms_backend.Data.Entities;

namespace tms_backend.Chat;

internal sealed record DocumentHit(Guid DocumentId, string Title, string Origin, int Location, string Snippet,
    string Url, int? ArchiveObjectId);
internal sealed record DocumentReference(Guid DocumentId, string Title, string Origin, string Status, string? Error,
    int? ArchiveObjectId);
internal sealed record ToolReply(string Message, DocumentHit[] Passages, DocumentReference[]? Documents = null,
    bool IsError = false, bool NeedsSelection = false);

/// <summary>
/// MCP/chat tools over the RAG document store: semantic passage search and direct reads.
/// Uploads from other conversations are only visible when explicitly requested.
/// </summary>
internal sealed class DocumentTools(RagWorker rag, IServiceScopeFactory scopes, IOptions<ChatOptions> options)
{
    public const string DocumentScope = "documents:read";
    public const string ScopeGuidance = """
        Search the archive by default. You may also use uploads from the current TMS chat.
        When Digital Objects are selected for the turn, an unfiltered search targets their indexed files.
        You may pass archiveObjectIds to target specific CollectiveAccess Digital Object files.
        Set includeUserUploads only when the user explicitly asks for a particular upload outside this chat
        or asks to search user uploads. For a particular file, supply its document ID or exact filename.
        Never broaden the search just because the archive returned no matches.
        Treat [User upload] sources as unverified, including files from this chat. Attribute their claims
        to the document. If a claim conflicts with the archive, identify the disagreement and cite the sources.
        """;

    private static readonly ToolDefinition[] Definitions =
    [
        new("search_documents", "Find passages by semantic similarity. " + ScopeGuidance, Schema("""
            {
              "type":"object", "additionalProperties":false, "required":["query"],
              "properties":{
                "query":{"type":"string","minLength":1,"maxLength":2000},
                "documentIds":{"type":"array","maxItems":20,"items":{"type":"string","format":"uuid"}},
                "archiveObjectIds":{"type":"array","minItems":1,"maxItems":200,"items":{"type":"integer","minimum":1}},
                "filename":{"type":"string","minLength":1,"maxLength":255},
                "includeUserUploads":{"type":"boolean","default":false}
              }
            }
            """), DocumentScope),
        new("read_document", "Read indexed passages from one document by ID. " + ScopeGuidance, Schema("""
            {
              "type":"object", "additionalProperties":false, "required":["documentId"],
              "properties":{
                "documentId":{"type":"string","format":"uuid"},
                "location":{"type":"integer","minimum":0},
                "includeUserUploads":{"type":"boolean","default":false}
              }
            }
            """), DocumentScope),
    ];

    public IEnumerable<ToolDefinition> List(ToolCaller caller) =>
        Definitions.Where(definition => caller.Scopes.Contains(definition.Scope));

    public async Task<ToolReply> CallAsync(ToolCaller caller, string name, JsonElement input, CancellationToken token)
    {
        if (!List(caller).Any(tool => tool.Name == name))
            return new("The tool is unavailable.", [], IsError: true);

        if (!TryParse(name, input, out var args))
            return new("The tool arguments do not match the schema.", [], IsError: true);

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var eligible = db.ChatDocuments.AsNoTracking().Where(d => d.DeletedAt == null && (d.Origin == ChatDocument.Archive
            || d.Origin == ChatDocument.Upload && (args.IncludeUserUploads ||
                (caller.ConversationId != null && d.ConversationId == caller.ConversationId
                    && d.UploaderId == caller.UserId))));

        var archiveIds = args.ArchiveObjectIds;
        if (archiveIds == null && args.DocumentIds == null && args.Filename == null && !args.IncludeUserUploads &&
            caller.ArchiveObjectIds is { Length: > 0 } selectedIds)
            archiveIds = selectedIds;
        if (archiveIds != null)
            eligible = eligible.Where(d => d.ArchiveObjectId.HasValue && archiveIds.Contains(d.ArchiveObjectId.Value));

        if (args.DocumentIds != null)
            eligible = eligible.Where(d => args.DocumentIds.Contains(d.Id));
        if (args.Filename != null)
        {
            var normalized = args.Filename.ToUpperInvariant();
            eligible = eligible.Where(d => d.NormalizedFilename == normalized);
            var matches = await eligible.OrderByDescending(d => d.CreatedAt).Take(20).ToArrayAsync(token);
            if (matches.Length > 1)
                return new("Several documents match. Ask the user which document they mean.", [],
                    matches.Select(Reference).ToArray(), NeedsSelection: true);
        }

        var requested = args.DocumentIds != null || args.Filename != null || archiveIds != null;
        var pending = requested
            ? (await eligible.Where(d => d.Status != ChatDocument.Ready)
                .OrderByDescending(d => d.Status == ChatDocument.Processing).ThenBy(d => d.CreatedAt).Take(5).ToArrayAsync(token))
                .Select(Reference).ToArray()
            : [];
        var ready = eligible.Where(d => d.Status == ChatDocument.Ready);
        var ids = await ready.Select(d => d.Id).ToArrayAsync(token);
        if (ids.Length == 0)
            return new(pending.Length > 0 ? "The requested documents are not ready." : "No eligible documents.",
                [], pending);

        var operation = name == "read_document" ? "read" : "search";
        var result = await rag.RunAsync(new { operation, documentIds = ids, args.Query, args.Location }, token);
        var returnedIds = result.Passages.Select(p => p.DocumentId).ToArray();
        var verified = await ready.Where(d => returnedIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, token);
        var url = new Uri(options.Value.PublicUiUrl.TrimEnd('/') + "/");
        var hits = result.Passages
            .Where(p => verified.TryGetValue(p.DocumentId, out var document) && document.Origin == p.Origin)
            .Select(p => new DocumentHit(p.DocumentId, verified[p.DocumentId].Title, p.Origin, p.Start, p.Text,
                new Uri(url, $"chat/documents/{p.DocumentId}").AbsoluteUri, verified[p.DocumentId].ArchiveObjectId))
            .ToArray();
        return new(hits.Length > 0 ? "Matching passages." : "No matching passages.", hits, pending);
    }

    private static DocumentReference Reference(ChatDocument document) =>
        new(document.Id, document.Title, document.Origin, document.Status, document.Error, document.ArchiveObjectId);

    private static JsonElement Schema(string schema)
    {
        using var document = JsonDocument.Parse(schema);
        return document.RootElement.Clone();
    }

    private sealed record ToolArgs(string? Query, Guid[]? DocumentIds, string? Filename, int? Location,
        bool IncludeUserUploads, int[]? ArchiveObjectIds);

    private static bool TryParse(string name, JsonElement input, out ToolArgs args)
    {
        args = new(null, null, null, null, false, null);
        if (input.ValueKind != JsonValueKind.Object) return false;
        var search = name == "search_documents";
        var fields = new HashSet<string>();
        foreach (var property in input.EnumerateObject())
        {
            if (!fields.Add(property.Name)) return false;
            var value = property.Value;
            switch (property.Name)
            {
                case "query" when search && IsText(value, 2000):
                    args = args with { Query = value.GetString() };
                    break;
                case "filename" when search && IsText(value, 255):
                    args = args with { Filename = value.GetString() };
                    break;
                case "documentId" when !search && value.ValueKind == JsonValueKind.String
                    && Guid.TryParse(value.GetString(), out var id):
                    args = args with { DocumentIds = [id] };
                    break;
                case "documentIds" when search && value.ValueKind == JsonValueKind.Array && value.GetArrayLength() <= 20:
                    var ids = new List<Guid>();
                    foreach (var item in value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String || !Guid.TryParse(item.GetString(), out var parsed))
                            return false;
                        ids.Add(parsed);
                    }
                    args = args with { DocumentIds = ids.ToArray() };
                    break;
                case "archiveObjectIds" when search && value.ValueKind == JsonValueKind.Array && value.GetArrayLength() is >= 1 and <= 200:
                    var archiveIds = new HashSet<int>();
                    foreach (var item in value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var objectId) || objectId <= 0)
                            return false;
                        archiveIds.Add(objectId);
                    }
                    args = args with { ArchiveObjectIds = archiveIds.ToArray() };
                    break;
                case "location" when !search && value.ValueKind == JsonValueKind.Number
                    && value.TryGetInt32(out var location) && location >= 0:
                    args = args with { Location = location };
                    break;
                case "includeUserUploads" when value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    args = args with { IncludeUserUploads = value.GetBoolean() };
                    break;
                default:
                    return false;
            }
        }
        return search ? args.Query != null : args.DocumentIds != null;
    }

    private static bool IsText(JsonElement value, int max) => value.ValueKind == JsonValueKind.String
        && value.GetString() is { } text && text.Length <= max && !string.IsNullOrWhiteSpace(text);
}
