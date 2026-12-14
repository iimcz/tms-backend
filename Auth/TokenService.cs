using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using tms_backend.Data;
using tms_backend.Data.Entities;

namespace tms_backend.Auth;

/// <summary>
/// An issued access + refresh token pair.
/// </summary>
public sealed record TokenPair(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt);

public interface ITokenService
{
    /// <summary>Issues a fresh access + refresh token pair for the given user.</summary>
    Task<TokenPair> IssueTokenPairAsync(ApplicationUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates and rotates a refresh token. Returns null when the token is unknown, expired
    /// or revoked. Reuse of an already-rotated token is treated as a compromise and revokes all
    /// remaining refresh tokens of the affected user.
    /// </summary>
    Task<TokenPair?> TryRefreshAsync(string refreshToken, CancellationToken cancellationToken = default);
}

/// <summary>
/// Issues RS256-signed access tokens and opaque refresh tokens. Refresh tokens are stored only
/// as SHA-256 hashes, rotated on every refresh, and replay of a revoked token revokes all of the
/// user's remaining tokens (assumed compromise).
/// </summary>
public sealed class TokenService(
    AppDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    IOptions<JwtOptions> jwtOptions,
    RsaKeyProvider keyProvider) : ITokenService
{
    private readonly JwtOptions _jwt = jwtOptions.Value;

    /// <inheritdoc />
    public async Task<TokenPair> IssueTokenPairAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        // Cleanup old tokens
        var utcNow = DateTimeOffset.UtcNow;
        await dbContext.RefreshTokens
            .Where(token => token.UserId == user.Id && token.ExpiresAt <= utcNow)
            .ExecuteDeleteAsync(cancellationToken);

        var (accessToken, accessTokenExpiresAt) = await CreateAccessTokenAsync(user);
        var (refreshToken, refreshTokenExpiresAt) = await CreateRefreshTokenAsync(user.Id, cancellationToken);
        return new TokenPair(accessToken, accessTokenExpiresAt, refreshToken, refreshTokenExpiresAt);
    }

    /// <inheritdoc />
    public async Task<TokenPair?> TryRefreshAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return null;
        }

        var tokenHash = HashToken(refreshToken);
        var stored = await dbContext.RefreshTokens
            .Include(t => t.User)
            .SingleOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

        if (stored is null)
        {
            return null;
        }

        var utcNow = DateTimeOffset.UtcNow;

        if (stored.RevokedAt is not null)
        {
            // A revoked token being replayed implies the token leaked - kill every session.
            var activeTokens = await dbContext.RefreshTokens
                .Where(t => t.UserId == stored.UserId && t.RevokedAt == null)
                .ToListAsync(cancellationToken);
            foreach (var token in activeTokens)
            {
                token.RevokedAt = utcNow;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            return null;
        }

        if (stored.ExpiresAt <= utcNow)
        {
            return null;
        }

        stored.RevokedAt = utcNow;
        var (accessToken, accessTokenExpiresAt) = await CreateAccessTokenAsync(stored.User);
        var (newRefreshToken, refreshTokenExpiresAt) = await CreateRefreshTokenAsync(stored.UserId, cancellationToken);

        return new TokenPair(accessToken, accessTokenExpiresAt, newRefreshToken, refreshTokenExpiresAt);
    }

    private async Task<(string Token, DateTimeOffset ExpiresAt)> CreateAccessTokenAsync(ApplicationUser user)
    {
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(_jwt.AccessTokenLifetimeMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        };

        foreach (var role in await userManager.GetRolesAsync(user))
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        // RS256 (RSA + SHA-256): the private key signs, remote stations verify with the
        // public key fetched from the JWKS endpoint — no shared secret distribution.
        var credentials = new SigningCredentials(
            new RsaSecurityKey(keyProvider.PrivateKey) { KeyId = _jwt.KeyId },
            SecurityAlgorithms.RsaSha256);

        var token = new JwtSecurityToken(
            issuer: _jwt.Issuer,
            audience: _jwt.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expiresAt.UtcDateTime,
            signingCredentials: credentials);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }

    private async Task<(string Token, DateTimeOffset ExpiresAt)> CreateRefreshTokenAsync(Guid userId, CancellationToken cancellationToken)
    {
        var expiresAt = DateTimeOffset.UtcNow.AddDays(_jwt.RefreshTokenLifetimeDays);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        dbContext.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = HashToken(token),
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = expiresAt,
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return (token, expiresAt);
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
