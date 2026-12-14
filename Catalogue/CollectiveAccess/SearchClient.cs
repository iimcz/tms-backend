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

    /// <summary>Searches digital objects and keeps only playable ones.</summary>
    public async Task<IList<Models.GamePackage>> GetGamePackages(string? searchTerm = null, CancellationToken cancellationToken = default)
    {
        var records = await SearchAsync<Models.GamePackage>(searchTerm, Tables.Objects, Types.DigitalObject,
            [BundleCodes.ObjectLabel, BundleCodes.ObjectId, BundleCodes.ObjectDescription, BundleCodes.ObjectDigitalObjectType],
            cancellationToken);
        return [..records.Where(r => r.Bundles.GetOptionalBundleValue(BundleCodes.ObjectDigitalObjectType) == "playable_object")];
    }

    internal Task<IList<DigitalObject>> GetDigitalObjectsAsync(string? searchTerm, CancellationToken cancellationToken) =>
        SearchAsync<DigitalObject>(searchTerm, Tables.Objects, Types.DigitalObject,
            [BundleCodes.ObjectLabel, BundleCodes.ObjectFileName, BundleCodes.ObjectDigitalObjectType], cancellationToken);

    internal Task<IList<ArchiveOccurrence>> GetOccurrencesAsync(string type, CancellationToken token) =>
        SearchAsync<ArchiveOccurrence>(null, Tables.Occurrences, type, [BundleCodes.OccurrenceLabel], token);

    private async Task<IList<T>> SearchAsync<T>(string? searchTerm, string table, string type, List<string> bundles,
        CancellationToken cancellationToken)
    {
        var request = new GraphQLRequest<SearchVars>()
        {
            Query = SEARCH_QUERY,
            Variables = new()
            {
                Search = searchTerm ?? "*",
                Table = table,
                Types = [type],
                Bundles = bundles
            }
        };

        var result = await PostAuthenticatedAsync<SearchVars, SearchRoot<T>>(ENDPOINT, request, cancellationToken);
        return result.Data?.Search?.Result ?? throw new HttpRequestException("CollectiveAccess omitted search results.");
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
