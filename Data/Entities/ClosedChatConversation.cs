namespace tms_backend.Data.Entities;

/// <summary>
/// Composite-keyed marker that a user closed a chat conversation. Closed conversations reject
/// new sessions and turns until the marker is removed (there is no reopen endpoint).
/// </summary>
public sealed class ClosedChatConversation
{
    public Guid UserId { get; init; }
    public Guid ConversationId { get; init; }
}
