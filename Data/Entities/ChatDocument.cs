namespace tms_backend.Data.Entities;

/// <summary>
/// A document available to the chat assistant: either a CollectiveAccess digital object queued
/// for archive download (<see cref="Archive"/>) or a user upload. The original file is stored on
/// disk under <see cref="Chat.ChatDocuments.ResolvePath"/> and indexed into the RAG store; the
/// row tracks the lifecycle via <see cref="Status"/>.
/// </summary>
public sealed class ChatDocument
{
    /// <summary>Origin value for documents pulled from the CollectiveAccess archive.</summary>
    public const string Archive = "archive";

    /// <summary>Origin value for files uploaded by a user in a chat conversation.</summary>
    public const string Upload = "user_upload";

    /// <summary>Status while the file is downloaded/indexed.</summary>
    public const string Processing = "processing";

    /// <summary>Status once the document is searchable.</summary>
    public const string Ready = "ready";

    /// <summary>Status when download or indexing failed; see <see cref="Error"/>.</summary>
    public const string Failed = "failed";

    public Guid Id { get; init; }
    public required string OriginalFilename { get; set; }
    public required string NormalizedFilename { get; set; }
    public required string MediaType { get; set; }
    public required string Origin { get; init; }
    public int? ArchiveObjectId { get; init; }
    public Guid? UploaderId { get; init; }
    public Guid? ConversationId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public string Status { get; set; } = Processing;

    /// <summary>Failure detail when <see cref="Status"/> is <see cref="Failed"/>.</summary>
    public string? Error { get; set; }

    /// <summary>Set when the owning user (uploads) or an admin deleted the document.</summary>
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>Set once the original file has been physically removed from disk.</summary>
    public DateTimeOffset? OriginalRemovedAt { get; set; }

    /// <summary>Set once the document has been purged from the RAG index.</summary>
    public DateTimeOffset? RemovedAt { get; set; }

    /// <summary>Display title; user uploads are prefixed so the model treats them as unverified.</summary>
    public string Title => Origin == Upload ? $"[User upload] {OriginalFilename}" : OriginalFilename;
}
