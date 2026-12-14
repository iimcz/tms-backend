namespace tms_backend.Data.Entities;

/// <summary>
/// A personal bearer token for MCP clients (<c>tms_...</c> secret, shown once at creation).
/// Only <see cref="SecretHash"/> is persisted; <see cref="Scopes"/> gate which tools the token may call.
/// </summary>
public sealed class McpPersonalToken
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public required string Name { get; init; }
    public required string SecretHash { get; init; }
    public required string[] Scopes { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? RevokedAt { get; set; }
}
