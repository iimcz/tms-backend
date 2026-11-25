namespace tms_backend.Data.Entities;

public sealed class ClosedChatConversation
{
    public Guid UserId { get; init; }
    public Guid ConversationId { get; init; }
}
