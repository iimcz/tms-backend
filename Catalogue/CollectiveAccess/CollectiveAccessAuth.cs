using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>
/// Handles JWT authentication with CollectiveAccess GraphQL API.
/// </summary>
public sealed class CollectiveAccessAuth
{
    private const string AUTH_QUERY = "query login($uname:String,$pwd:String){login(username:$uname,password:$pwd){jwt}}";
    private const string CONFIG_SECTION = "CollectiveAccessAPI";

    private readonly SemaphoreSlim _semaphore = new(1, 1);

    private readonly IHttpClientFactory _clientFactory;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly string _baseUrl;
    private readonly string _username;
    private readonly string _password;
    private readonly TimeSpan _tokenValidity;

    private string _token = string.Empty;
    private DateTime _tokenTimeStamp;

    public CollectiveAccessAuth(IOptions<CollectiveAccessOptions> options, IHttpClientFactory clientFactory)
    {
        _clientFactory = clientFactory;

        _jsonOptions = new() {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        _baseUrl = options.Value.BaseUrl;
        _username = options.Value.Username;
        _password = options.Value.Password;
        _tokenValidity = options.Value.TokenValidity;

        // Ensure the initial null token is immediately invalid.
        _tokenTimeStamp = DateTime.Now - _tokenValidity;
    }

    /// <summary>Returns a cached JWT, logging in again when it is older than <c>TokenValidity</c>; the refresh is serialized.</summary>
    public async Task<string> GetValidTokenAsync(CancellationToken cancellationToken = default)
    {
        // Use a semaphore so that we don't try to refresh a token multiple times in parallel.
        await _semaphore.WaitAsync(cancellationToken);

        try
        {
            if (_tokenTimeStamp + _tokenValidity > DateTime.Now)
            {
                return _token;
            }

            using var client = _clientFactory.CreateClient();
            client.BaseAddress = new(_baseUrl.TrimEnd('/') + "/");

            var request = new GraphQLRequest<AuthParams>() {
                Query = AUTH_QUERY,
                Variables = new() {
                    Uname = _username,
                    Pwd = _password
                }
            };

            using var response = await client.PostAsJsonAsync("service.php/auth", request, _jsonOptions, cancellationToken);
            var data = await response.Content.ReadFromJsonAsync<GraphQLResponse<AuthData>>(_jsonOptions, cancellationToken);

            var jwt = data?.Data?.Jwt;
            if (!response.IsSuccessStatusCode || data is not { Ok: true } || string.IsNullOrWhiteSpace(jwt))
            {
                throw new HttpRequestException("CollectiveAccess authentication failed.", null, response.StatusCode);
            }

            _token = jwt;
            _tokenTimeStamp = DateTime.Now;
            return _token;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public class AuthParams
    {
        public string Uname { get; set; } = string.Empty;
        public string Pwd { get; set; } = string.Empty;
    }

    public class AuthData
    {
        public JsonObject Login { get; set; } = new();

        public string Jwt => Login?["jwt"]?.ToString() ?? string.Empty;
    }
}
