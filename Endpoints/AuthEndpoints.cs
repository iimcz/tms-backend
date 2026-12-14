using Microsoft.AspNetCore.Identity;
using tms_backend.Auth;
using tms_backend.Data;
using tms_backend.Data.Entities;

namespace tms_backend.Endpoints;

/// <summary>
/// Public authentication endpoints: login and token refresh. Everything else in the API is
/// admin-only (see the fallback authorization policy).
/// </summary>
public static class AuthEndpoints
{
    /// <summary>Maps <c>POST /api/auth/login</c> and <c>POST /api/auth/refresh</c>, both anonymous.</summary>
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Auth");

        group.MapPost("/login", LoginAsync).AllowAnonymous();
        group.MapPost("/refresh", RefreshAsync).AllowAnonymous();

        return app;
    }

    /// <summary>Login payload; an unknown user and a wrong password return the same 401.</summary>
    public sealed record LoginRequest(string UserName, string Password);

    /// <summary>Refresh payload carrying the opaque refresh token from a previous login.</summary>
    public sealed record RefreshRequest(string RefreshToken);

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser> userManager,
        ITokenService tokenService,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.UserName) || string.IsNullOrWhiteSpace(request.Password))
        {
            return Results.BadRequest(new { message = "UserName and Password are required." });
        }

        var user = await userManager.FindByNameAsync(request.UserName);
        if (user is null)
        {
            // Do not reveal whether the user exists.
            return Results.Unauthorized();
        }

        var result = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: false);
        if (!result.Succeeded)
        {
            return Results.Unauthorized();
        }

        user.LastLoginAt = DateTimeOffset.UtcNow;
        await userManager.UpdateAsync(user);

        var pair = await tokenService.IssueTokenPairAsync(user, cancellationToken);
        return Results.Ok(pair);
    }

    private static async Task<IResult> RefreshAsync(
        RefreshRequest request,
        ITokenService tokenService,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return Results.BadRequest(new { message = "RefreshToken is required." });
        }

        var pair = await tokenService.TryRefreshAsync(request.RefreshToken, cancellationToken);
        return pair is null ? Results.Unauthorized() : Results.Ok(pair);
    }
}
