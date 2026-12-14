using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using tms_backend.Auth;
using tms_backend.Data.Entities;

namespace tms_backend.Data;

/// <summary>Bootstrap admin credentials, bound from the <c>Seed</c> configuration section. Both empty means no admin is seeded.</summary>
public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    public string? AdminUserName { get; set; }

    public string? AdminPassword { get; set; }
}

/// <summary>
/// Seeds the database with the well-known roles and a bootstrap administrator. This exists
/// because the API intentionally has no self-service registration endpoint.
/// </summary>
public static class DbSeeder
{
    /// <summary>Creates the well-known roles (idempotent) and, when configured, the bootstrap admin user.</summary>
    public static async Task SeedAsync(IServiceProvider services)
    {
        var roleManager = services.GetRequiredService<RoleManager<ApplicationRole>>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var options = services.GetRequiredService<IOptions<SeedOptions>>().Value;

        foreach (var roleName in AppRoles.All)
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                await roleManager.CreateAsync(new ApplicationRole
                {
                    Name = roleName,
                    CreatedAt = DateTimeOffset.UtcNow,
                });
            }
        }

        if (string.IsNullOrWhiteSpace(options.AdminUserName) ||
            string.IsNullOrWhiteSpace(options.AdminPassword))
        {
            return;
        }

        if (await userManager.FindByNameAsync(options.AdminUserName) is not null)
        {
            return;
        }

        var admin = new ApplicationUser
        {
            UserName = options.AdminUserName,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        var result = await userManager.CreateAsync(admin, options.AdminPassword);
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Failed to seed the bootstrap admin user: {errors}");
        }

        await userManager.AddToRoleAsync(admin, AppRoles.Administrator);
    }
}
