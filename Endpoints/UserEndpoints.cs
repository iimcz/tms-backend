using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using tms_backend.Auth;
using tms_backend.Data.Entities;

namespace tms_backend.Endpoints;

/// <summary>
/// Admin-only user management: creation, editing, deletion and role assignment.
/// This is an internal management system - there is no self-service registration.
/// </summary>
public static class UserEndpoints
{
    /// <summary>Maps the admin-only <c>/api/users</c> CRUD + role endpoints and <c>GET /api/roles</c>.</summary>
    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/users").WithTags("Users");
        group.RequireAuthorization(AppPolicies.Administrator);

        group.MapPost("/", CreateUserAsync);
        group.MapGet("/", ListUsersAsync);
        group.MapGet("/{id:guid}", GetUserAsync);
        group.MapPut("/{id:guid}", UpdateUserAsync);
        group.MapDelete("/{id:guid}", DeleteUserAsync);
        group.MapGet("/{id:guid}/roles", GetUserRolesAsync);
        group.MapPut("/{id:guid}/roles", SetUserRolesAsync);

        app.MapGet("/api/roles", ListRolesAsync)
            .RequireAuthorization(AppPolicies.Administrator)
            .WithTags("Users");

        return app;
    }

    /// <summary>Create payload; at least one existing role is required.</summary>
    public sealed record CreateUserRequest(string UserName, string Password, string? Email, IEnumerable<string>? Roles);

    /// <summary>Update payload; null fields are left unchanged, a non-empty password replaces the old one.</summary>
    public sealed record UpdateUserRequest(string? UserName, string? Email, string? Password);

    /// <summary>Full role replacement; at least one existing role is required.</summary>
    public sealed record SetUserRolesRequest(IEnumerable<string>? Roles);

    /// <summary>Public view of a user with their roles.</summary>
    public sealed record UserDto(
        Guid Id,
        string UserName,
        string? Email,
        DateTimeOffset CreatedAt,
        DateTimeOffset? LastLoginAt,
        DateTimeOffset? LockoutEnd,
        IReadOnlyList<string> Roles);

    public sealed record RoleDto(Guid Id, string Name);

    private static async Task<IResult> CreateUserAsync(
        CreateUserRequest request,
        UserManager<ApplicationUser> userManager,
        RoleManager<ApplicationRole> roleManager,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.UserName) || string.IsNullOrWhiteSpace(request.Password))
        {
            return Results.BadRequest(new { message = "UserName and Password are required." });
        }

        var roles = NormalizeRoles(request.Roles);
        if (roles.Count == 0)
        {
            return Results.BadRequest(new { message = "At least one role is required." });
        }

        foreach (var roleName in roles)
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                return Results.BadRequest(new { message = $"Role '{roleName}' does not exist." });
            }
        }

        var user = new ApplicationUser
        {
            UserName = request.UserName,
            Email = request.Email,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        var result = await userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            return IdentityFailure(result);
        }

        var addToRoles = await userManager.AddToRolesAsync(user, roles);
        if (!addToRoles.Succeeded)
        {
            return IdentityFailure(addToRoles);
        }

        var dto = await ToDtoAsync(userManager, user);
        return Results.Created($"/api/users/{dto.Id}", dto);
    }

    private static async Task<IResult> ListUsersAsync(
        UserManager<ApplicationUser> userManager,
        CancellationToken cancellationToken)
    {
        var users = await userManager.Users
            .OrderBy(u => u.UserName)
            .ToListAsync(cancellationToken);

        var dtos = new List<UserDto>(users.Count);
        foreach (var user in users)
        {
            dtos.Add(await ToDtoAsync(userManager, user));
        }

        return Results.Ok(dtos);
    }

    private static async Task<IResult> GetUserAsync(
        Guid id,
        UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        return user is null ? Results.NotFound() : Results.Ok(await ToDtoAsync(userManager, user));
    }

    private static async Task<IResult> UpdateUserAsync(
        Guid id,
        UpdateUserRequest request,
        UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return Results.NotFound();
        }

        if (!string.IsNullOrWhiteSpace(request.UserName) &&
            !string.Equals(request.UserName, user.UserName, StringComparison.Ordinal))
        {
            var setUserName = await userManager.SetUserNameAsync(user, request.UserName);
            if (!setUserName.Succeeded)
            {
                return IdentityFailure(setUserName);
            }
        }

        if (request.Email is not null)
        {
            var setEmail = await userManager.SetEmailAsync(user, request.Email);
            if (!setEmail.Succeeded)
            {
                return IdentityFailure(setEmail);
            }
        }

        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            var removePassword = await userManager.RemovePasswordAsync(user);
            if (!removePassword.Succeeded)
            {
                return IdentityFailure(removePassword);
            }

            var addPassword = await userManager.AddPasswordAsync(user, request.Password);
            if (!addPassword.Succeeded)
            {
                return IdentityFailure(addPassword);
            }
        }

        return Results.Ok(await ToDtoAsync(userManager, user));
    }

    private static async Task<IResult> DeleteUserAsync(
        Guid id,
        UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return Results.NotFound();
        }

        var result = await userManager.DeleteAsync(user);
        return result.Succeeded ? Results.NoContent() : IdentityFailure(result);
    }

    private static async Task<IResult> GetUserRolesAsync(
        Guid id,
        UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return Results.NotFound();
        }

        var roles = await userManager.GetRolesAsync(user);
        return Results.Ok(new { id = user.Id, roles });
    }

    private static async Task<IResult> SetUserRolesAsync(
        Guid id,
        SetUserRolesRequest request,
        UserManager<ApplicationUser> userManager,
        RoleManager<ApplicationRole> roleManager)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return Results.NotFound();
        }

        var desiredRoles = NormalizeRoles(request.Roles);
        if (desiredRoles.Count == 0)
        {
            return Results.BadRequest(new { message = "At least one role is required." });
        }

        foreach (var roleName in desiredRoles)
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                return Results.BadRequest(new { message = $"Role '{roleName}' does not exist." });
            }
        }

        var currentRoles = await userManager.GetRolesAsync(user);

        var rolesToRemove = currentRoles.Except(desiredRoles, StringComparer.OrdinalIgnoreCase).ToList();
        var rolesToAdd = desiredRoles.Except(currentRoles, StringComparer.OrdinalIgnoreCase).ToList();

        if (rolesToRemove.Count > 0)
        {
            var removeResult = await userManager.RemoveFromRolesAsync(user, rolesToRemove);
            if (!removeResult.Succeeded)
            {
                return IdentityFailure(removeResult);
            }
        }

        if (rolesToAdd.Count > 0)
        {
            var addResult = await userManager.AddToRolesAsync(user, rolesToAdd);
            if (!addResult.Succeeded)
            {
                return IdentityFailure(addResult);
            }
        }

        var roles = await userManager.GetRolesAsync(user);
        return Results.Ok(new { id = user.Id, roles });
    }

    private static async Task<IResult> ListRolesAsync(
        RoleManager<ApplicationRole> roleManager,
        CancellationToken cancellationToken)
    {
        var roles = await roleManager.Roles
            .OrderBy(r => r.Name)
            .Select(r => new RoleDto(r.Id, r.Name!))
            .ToListAsync(cancellationToken);

        return Results.Ok(roles);
    }

    private static List<string> NormalizeRoles(IEnumerable<string>? roles) =>
        roles?
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];

    private static IResult IdentityFailure(IdentityResult result) =>
        Results.ValidationProblem(result.Errors.ToDictionary(
            e => e.Code,
            e => new[] { e.Description }));

    private static async Task<UserDto> ToDtoAsync(UserManager<ApplicationUser> userManager, ApplicationUser user)
    {
        var roles = await userManager.GetRolesAsync(user);
        return new UserDto(
            user.Id,
            user.UserName!,
            user.Email,
            user.CreatedAt,
            user.LastLoginAt,
            user.LockoutEnd,
            [.. roles]);
    }
}
