using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>
/// Low-level CollectiveAccess GraphQL HTTP client for the chat/MCP tools: fixed endpoint paths,
/// response size caps, and a guard that fails if the server echoes back auth material.
/// </summary>
internal sealed class CollectiveAccessGraphQLClient(IHttpClientFactory clients, CollectiveAccessAuth auth,
    IOptions<CollectiveAccessOptions> options)
{
    public const string ClientName = "CollectiveAccessGraphQL";
    private const int QueryResponseBytes = 64 * 1024;
    private const int SchemaResponseBytes = 256 * 1024;

    private static readonly Dictionary<string, string> Paths = new(StringComparer.Ordinal)
    {
        ["search"] = "service.php/search",
        ["item"] = "service.php/item",
        ["schema"] = "service.php/schema",
        ["browse"] = "service.php/browse",
    };

    public static IEnumerable<string> Endpoints => Paths.Keys;
    public static bool SupportsEndpoint(string endpoint) => Paths.ContainsKey(endpoint);

    public async Task<GraphQLHttpReply> QueryAsync(string endpoint, string query, JsonElement? variables,
        CancellationToken token)
    {
        using var timeout = StartTimeout(token);
        var jwt = await GetTokenAsync(timeout.Token);
        return await SendAsync(endpoint, query, variables, jwt, QueryResponseBytes, timeout.Token);
    }

    public async Task<GraphQLHttpReply> IntrospectAsync(string endpoint, string query, CancellationToken token)
    {
        using var timeout = StartTimeout(token);
        var reply = await SendAsync(endpoint, query, null, null, SchemaResponseBytes, timeout.Token);
        if (reply.Status is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)) return reply;

        var jwt = await GetTokenAsync(timeout.Token);
        return await SendAsync(endpoint, query, null, jwt, SchemaResponseBytes, timeout.Token);
    }

    private async Task<string> GetTokenAsync(CancellationToken token)
    {
        var jwt = await auth.GetValidTokenAsync(token);
        if (string.IsNullOrWhiteSpace(jwt)) throw new HttpRequestException("CollectiveAccess authentication failed.");
        return jwt;
    }

    private async Task<GraphQLHttpReply> SendAsync(string endpoint, string query, JsonElement? variables,
        string? jwt, int responseBytes, CancellationToken token)
    {
        using var client = clients.CreateClient(ClientName);
        var baseUri = new Uri(options.Value.BaseUrl.TrimEnd('/') + "/");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, Paths[endpoint]))
        {
            Content = JsonContent.Create(new { query, variables }),
        };
        request.Headers.Accept.ParseAdd("application/json");
        if (jwt != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        await response.Content.LoadIntoBufferAsync(responseBytes, token);
        var body = await response.Content.ReadAsStringAsync(token);
        if (jwt != null && body.Contains(jwt, StringComparison.Ordinal))
            throw new HttpRequestException("CollectiveAccess returned authentication material.");

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        var isJson = string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mediaType, "text/json", StringComparison.OrdinalIgnoreCase) ||
            mediaType?.EndsWith("+json", StringComparison.OrdinalIgnoreCase) == true;
        return new(response.StatusCode, isJson && body.AsSpan().TrimStart().StartsWith("{") ? body : null);
    }

    private static CancellationTokenSource StartTimeout(CancellationToken token)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        return timeout;
    }
}

/// <summary>Raw GraphQL HTTP reply; <see cref="Body"/> is null unless the response was JSON.</summary>
internal sealed record GraphQLHttpReply(HttpStatusCode Status, string? Body)
{
    public bool IsError => (int)Status is < 200 or >= 300;
}
