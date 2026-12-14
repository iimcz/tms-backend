using System.Text.Json;
using Microsoft.Extensions.Options;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>
/// Base client for CollectiveAccess GraphQL API with authentication support.
/// </summary>
public abstract class BaseCollectiveAccessClient
{
    private const string CONFIG_SECTION = "CollectiveAccessAPI";

    private readonly IHttpClientFactory _clientFactory;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly CollectiveAccessAuth _auth;
    private readonly string _baseUrl;

    protected BaseCollectiveAccessClient(IOptions<CollectiveAccessOptions> options, IHttpClientFactory clientFactory, CollectiveAccessAuth auth)
    {
        _clientFactory = clientFactory;
        _auth = auth;

        _serializerOptions = new JsonSerializerOptions() {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        _baseUrl = options.Value.BaseUrl;
    }

    /// <summary>POSTs a GraphQL request with a fresh JWT injected into the variables; throws on HTTP or GraphQL errors.</summary>
    protected async Task<GraphQLResponse<TOutData>> PostAuthenticatedAsync<TInVars, TOutData>(
        string endpoint,
        GraphQLRequest<TInVars> request,
        CancellationToken cancellationToken = default)
        where TInVars : GraphQLAuthVars
    {
        using var client = _clientFactory.CreateClient();
        client.BaseAddress = new(_baseUrl.TrimEnd('/') + "/");

        request.Variables.Jwt = await _auth.GetValidTokenAsync(cancellationToken);

        using var response = await client.PostAsJsonAsync(endpoint, request, _serializerOptions, cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<GraphQLResponse<TOutData>>(cancellationToken);

        if (!response.IsSuccessStatusCode || (result != null && !result.Ok) || result == null)
        {
            throw new HttpRequestException(result?.Errors?.ToString(), null, response.StatusCode);
        }

        return result;
    }
}
