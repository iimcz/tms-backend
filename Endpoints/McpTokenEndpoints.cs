using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using tms_backend.Auth;
using tms_backend.Chat;
using tms_backend.Data;
using tms_backend.Data.Entities;

namespace tms_backend.Endpoints;

/// <summary>
/// Manages the caller's personal MCP bearer tokens: list, create (the secret is returned exactly
/// once in the response) and revoke. Requires the ChatUser policy.
/// </summary>
public static class McpTokenEndpoints
{
    /// <summary>Maps the <c>/api/mcp/tokens</c> CRUD group.</summary>
    public static IEndpointRouteBuilder MapMcpTokens(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/mcp/tokens").WithTags("MCP").RequireAuthorization(AppPolicies.ChatUser);
        group.MapGet("", ListAsync);
        group.MapPost("", CreateAsync);
        group.MapDelete("/{tokenId:guid}", RevokeAsync);
        return app;
    }

    private sealed record CreateTokenRequest(string Name, string[] Scopes, DateTimeOffset ExpiresAt);
    private sealed record TokenInfo(Guid Id, string Name, string[] Scopes, DateTimeOffset CreatedAt,
        DateTimeOffset ExpiresAt, DateTimeOffset? RevokedAt);

    private static async Task<IResult> ListAsync(ClaimsPrincipal user, AppDbContext db, CancellationToken token)
    {
        var userId = UserId(user);
        var tokens = await db.McpPersonalTokens.AsNoTracking().Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new TokenInfo(t.Id, t.Name, t.Scopes, t.CreatedAt, t.ExpiresAt, t.RevokedAt))
            .ToArrayAsync(token);
        return Results.Ok(tokens);
    }

    private static async Task<IResult> CreateAsync(CreateTokenRequest request, HttpContext context,
        AppDbContext db, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100 || request.Scopes is not { Length: > 0 and <= 2 }
            || request.Scopes.Any(s => s is not (DocumentTools.DocumentScope or CollectiveAccessTools.Scope))
            || request.ExpiresAt <= now)
            return Results.BadRequest(new { code = "invalid_token", message = "Supply a name, allowed scopes, and a future expiry." });

        var secret = "tms_" + WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var token = new McpPersonalToken
        {
            Id = Guid.NewGuid(),
            UserId = UserId(context.User),
            Name = name,
            Scopes = request.Scopes.Distinct().ToArray(),
            SecretHash = McpBearerHandler.Hash(secret),
            CreatedAt = now,
            ExpiresAt = request.ExpiresAt.ToUniversalTime(),
        };
        db.McpPersonalTokens.Add(token);
        await db.SaveChangesAsync(cancellationToken);
        context.Response.Headers.CacheControl = "no-store";
        return Results.Json(new { token.Id, token.Name, token.Scopes, token.CreatedAt, token.ExpiresAt, secret },
            statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> RevokeAsync(Guid tokenId, ClaimsPrincipal user, AppDbContext db,
        CancellationToken cancellationToken)
    {
        var userId = UserId(user);
        var token = await db.McpPersonalTokens
            .SingleOrDefaultAsync(t => t.Id == tokenId && t.UserId == userId, cancellationToken);
        if (token is null) return Results.NotFound(new { code = "token_not_found", message = "Token not found." });
        if (token.RevokedAt is null)
        {
            token.RevokedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }
        return Results.NoContent();
    }

    internal static Guid UserId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
