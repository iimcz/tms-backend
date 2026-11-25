using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;
using tms_backend.Auth;
using tms_backend.Endpoints;

namespace tms_backend.Chat;

internal static class McpRegistration
{
    private const string PolicyName = "McpPersonalToken";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IServiceCollection AddTmsMcp(this IServiceCollection services)
    {
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, McpBearerHandler>(McpBearerHandler.SchemeName, _ => { });
        services.AddAuthorizationBuilder().AddPolicy(PolicyName, policy => policy
            .AddAuthenticationSchemes(McpBearerHandler.SchemeName)
            .RequireAuthenticatedUser()
            .RequireRole(AppRoles.Administrator, AppRoles.Researcher));
        services.AddMcpServer(options => options.ServerInfo = new() { Name = "TMS", Version = "1.0" })
            .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
            .WithListToolsHandler((request, _) =>
            {
                var registry = request.Services!.GetRequiredService<DocumentTools>();
                return ValueTask.FromResult(new ListToolsResult
                {
                    Tools = registry.List(Caller(request.User!)).Select(tool => new Tool
                    {
                        Name = tool.Name,
                        Description = tool.Description,
                        InputSchema = tool.InputSchema,
                        Annotations = new ToolAnnotations { ReadOnlyHint = true, DestructiveHint = false },
                    }).ToArray(),
                });
            })
            .WithCallToolHandler(async (request, token) =>
            {
                var registry = request.Services!.GetRequiredService<DocumentTools>();
                var arguments = JsonSerializer.SerializeToElement(request.Params!.Arguments, Json);
                ToolReply reply;
                try
                {
                    reply = await registry.CallAsync(Caller(request.User!), request.Params.Name, arguments, token);
                }
                catch (Exception e) when (!token.IsCancellationRequested)
                {
                    request.Services!.GetRequiredService<ILoggerFactory>().CreateLogger("TmsMcp")
                        .LogWarning(e, "MCP document tool failed");
                    reply = new("Document retrieval failed.", [], IsError: true);
                }
                return new CallToolResult
                {
                    IsError = reply.IsError,
                    Content = [new TextContentBlock { Text = JsonSerializer.Serialize(reply, Json) }],
                };
            });
        return services;
    }

    public static void MapTmsMcp(this IEndpointRouteBuilder app) =>
        app.MapMcp("/mcp").RequireAuthorization(PolicyName);

    private static ToolCaller Caller(ClaimsPrincipal user) =>
        new(McpTokenEndpoints.UserId(user), null, user.FindAll(McpBearerHandler.ScopeClaim).Select(c => c.Value).ToArray());
}
