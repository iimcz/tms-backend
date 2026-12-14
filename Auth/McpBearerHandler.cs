using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using tms_backend.Data;
using tms_backend.Data.Entities;

namespace tms_backend.Auth;

/// <summary>
/// Authenticates MCP clients with personal tokens (<c>tms_...</c> bearer secrets). Only the
/// SHA-256 hash of a token is stored; tokens are limited to Administrator/Researcher users and
/// carry the scopes granted at creation. Requires HTTPS — the app sits behind nginx, so
/// <see cref="HttpRequest.IsHttps"/> reflects the forwarded <c>X-Forwarded-Proto</c>; JWT
/// login/refresh have no equivalent in-code check.
/// </summary>
internal sealed class McpBearerHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, AppDbContext database, UserManager<ApplicationUser> users)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "McpBearer";
    public const string ScopeClaim = "tms_mcp_scope";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.IsHttps)
            return AuthenticateResult.Fail("MCP requires HTTPS.");
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header)
            || !header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        if (header.Parameter is not { Length: 47 } secret || !secret.StartsWith("tms_", StringComparison.Ordinal))
            return AuthenticateResult.Fail("Invalid MCP token.");

        var hash = Hash(secret);
        var now = DateTimeOffset.UtcNow;
        var token = await database.McpPersonalTokens.AsNoTracking()
            .SingleOrDefaultAsync(t => t.SecretHash == hash && t.RevokedAt == null && t.ExpiresAt > now,
                Context.RequestAborted);
        if (token is null) return AuthenticateResult.Fail("Invalid MCP token.");

        var user = await users.FindByIdAsync(token.UserId.ToString());
        if (user is null) return AuthenticateResult.Fail("Invalid MCP token.");
        var roles = await users.GetRolesAsync(user);
        if (!roles.Contains(AppRoles.Administrator) && !roles.Contains(AppRoles.Researcher))
            return AuthenticateResult.Fail("Invalid MCP token.");

        var identity = new ClaimsIdentity(SchemeName);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, token.UserId.ToString()));
        identity.AddClaims(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        identity.AddClaims(token.Scopes.Select(scope => new Claim(ScopeClaim, scope)));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        return base.HandleChallengeAsync(properties);
    }

    internal static string Hash(string secret) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}
