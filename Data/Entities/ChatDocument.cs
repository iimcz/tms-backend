namespace tms_backend.Data.Entities;

public sealed class ChatDocument
{
    public const string Archive = "archive";
    public const string Upload = "user_upload";
    public const string Processing = "processing";
    public const string Ready = "ready";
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
    public string? Error { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public DateTimeOffset? OriginalRemovedAt { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }

    public string Title => Origin == Upload ? $"[User upload] {OriginalFilename}" : OriginalFilename;
}
