using System.Text.Json.Serialization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using tms_backend.Auth;
using tms_backend.Catalogue;
using tms_backend.Data;
using tms_backend.Endpoints;
using tms_backend.Extensions;
using tms_backend.Grpc;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptionsWithValidateOnStart<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .ValidateDataAnnotations();
builder.Services.Configure<SeedOptions>(builder.Configuration.GetSection(SeedOptions.SectionName));
builder.Services.AddOptionsWithValidateOnStart<GrpcClientOptions>()
    .Bind(builder.Configuration.GetSection(GrpcClientOptions.SectionName))
    .ValidateDataAnnotations();
builder.Services.AddOptionsWithValidateOnStart<PcRegistrationOptions>()
    .Bind(builder.Configuration.GetSection(PcRegistrationOptions.SectionName))
    .ValidateDataAnnotations();

builder.Services.AddDatabase(builder.Configuration);

// Load or generate the RSA key pair before wiring up auth — TokenService and the JWT
// bearer validation both need it. The private key is persisted to Jwt:PrivateKeyPath.
var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
    ?? throw new InvalidOperationException($"Missing the '{JwtOptions.SectionName}' configuration section.");
var keyProvider = new RsaKeyProvider(jwtOptions.PrivateKeyPath, jwtOptions.KeyId);
builder.Services.AddSingleton(keyProvider);

builder.Services.AddIdentityAndAuthentication(builder.Configuration, keyProvider);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddSingleton<GrpcChannelFactory>();
builder.Services.AddSingleton<TmsAgentClients>();

// Catalogue + URL-seam placeholders until the remote store / URL production specs are known
// (PLAN.md §5 and deferred items).
builder.Services.AddSingleton<IGameCatalogue, PlaceholderGameCatalogue>();
builder.Services.AddSingleton<IKioskCatalogue, PlaceholderKioskCatalogue>();
builder.Services.AddSingleton<IPackageUrlProvider, PlaceholderPackageUrlProvider>();
builder.Services.AddProblemDetails();

// Serialize/deserialize enums as strings (e.g. {"status":"Visible"}) in API payloads.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// The app runs behind nginx which terminates TLS; trust its forwarded headers so the app
// sees the real client IP and scheme. Clearing the proxy lists trusts any forwarder - only
// safe as long as nginx is the single entrypoint to the app.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();

// The API has no registration endpoint, so apply migrations and seed the roles + bootstrap
// admin (see the Seed configuration section) before accepting traffic.
await using (var scope = app.Services.CreateAsyncScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await dbContext.Database.MigrateAsync();
    await DbSeeder.SeedAsync(scope.ServiceProvider);
}

app.MapJwksEndpoints();
app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapPcEndpoints();
app.MapCatalogueEndpoints();
app.MapPcStateEndpoints();
app.MapImportEndpoints();

app.Run();
