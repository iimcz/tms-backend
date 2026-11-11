using Microsoft.Extensions.Options;
using tms_backend.Catalogue.CollectiveAccess.Models;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>
/// Client for searching CollectiveAccess items using GraphQL.
/// </summary>
public sealed class SearchClient : BaseCollectiveAccessClient
{
    private const string SEARCH_QUERY = """
        query search($jwt: String, $search: String, $table: String, $types: [String], $bundles: [String])
        {
            search(jwt: $jwt, search: $search, table: $table, restrictToTypes: $types, bundles: $bundles)
            {
                result
                {
                    id
                    idno
                    bundles { code, dataType, name, values { id, locale, value} }
                }
            }
        }
    """;
    private const string ENDPOINT = "service.php/search";

    public SearchClient(IOptions<CollectiveAccessOptions> options, IHttpClientFactory clientFactory, CollectiveAccessAuth auth)
        : base(options, clientFactory, auth)
    {
    }

    public async Task<IList<Models.GamePackage>> GetGamePackages(string? searchTerm = null, CancellationToken cancellationToken = default)
    {
        var request = new GraphQLRequest<SearchVars>()
        {
            Query = SEARCH_QUERY,
            Variables = new()
            {
                Search = searchTerm ?? "*",
                Table = Tables.Objects,
                Types = [Types.DigitalObject],
                Bundles = [BundleCodes.ObjectLabel, BundleCodes.ObjectId, BundleCodes.ObjectDescription, BundleCodes.ObjectDigitalObjectType]
            }
        };

        var result = await PostAuthenticatedAsync<SearchVars, SearchRoot<Models.GamePackage>>(ENDPOINT, request, cancellationToken);
        return [..result.Data.Search.Result.Where(r => r.Bundles.GetOptionalBundleValue(BundleCodes.ObjectDigitalObjectType) == "playable_object")];
    }

    public class SearchVars : GraphQLAuthVars
    {
        public string Search { get; set; } = string.Empty;
        public string Table { get; set; } = string.Empty;
        public List<string> Types { get; set; } = new();
        public List<string> Bundles { get; set; } = new();
    }

    public class SearchResults<T>
    {
        public int Count { get; set; }
        public IList<T> Result { get; set; } = new List<T>();
    }

    public class SearchRoot<T>
    {
        public SearchResults<T> Search { get; set; } = new();
    }
}
