using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using tms_backend.Auth;
using tms_backend.Data;
using tms_backend.Data.Entities;

namespace tms_backend.Extensions;

/// <summary>Composition-root DI extensions.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the database context on PostgreSQL.
    /// </summary>
    public static IServiceCollection AddDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        return services.AddDbContext<AppDbContext>(options => options.UseNpgsql(
            configuration.GetConnectionString("Database")));
    }

    /// <summary>
    /// Registers Identity with Guid keys, JWT bearer authentication and a default-deny
    /// authorization setup: every endpoint requires authentication unless it is explicitly
    /// <c>[AllowAnonymous]</c>; admin-only endpoints additionally require the Administrator role.
    /// Tokens are validated with the RSA public key (the private key stays on this machine).
    /// </summary>
    public static IServiceCollection AddIdentityAndAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        RsaKeyProvider keyProvider)
    {
        services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = false;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredLength = 8;
                options.Lockout.AllowedForNewUsers = false;
            })
            .AddRoles<ApplicationRole>()
            .AddSignInManager<SignInManager<ApplicationUser>>()
            .AddEntityFrameworkStores<AppDbContext>();

        var jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
            ?? throw new InvalidOperationException($"Missing the '{JwtOptions.SectionName}' configuration section.");

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    // The public key is sufficient for validation — RSA signatures verify
                    // with either key, but using only the public key makes the intent clear.
                    IssuerSigningKey = new RsaSecurityKey(keyProvider.PublicKey) { KeyId = jwt.KeyId },
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
            });

        services.AddAuthorization(options =>
        {
            options.AddPolicy(AppPolicies.Administrator, policy => policy.RequireRole(AppRoles.Administrator));
            options.AddPolicy(AppPolicies.ChatUser, policy => policy
                .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireRole(AppRoles.Administrator, AppRoles.Researcher));
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        });

        return services;
    }
}
