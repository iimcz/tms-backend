using Microsoft.Extensions.Options;
using tms_backend.Catalogue.CollectiveAccess.Models;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>
/// Client for retrieving individual items from CollectiveAccess.
/// </summary>
public sealed class ItemClient : BaseCollectiveAccessClient
{
    private const string GET_QUERY = """
        query get($jwt: String, $id: Int, $table: String, $bundles: [String])
        {
            get(jwt: $jwt, id: $id, table: $table, bundles: $bundles)
            {
                id
                idno
                bundles { code, dataType, name, values { id, locale, value } }
            }
        }
    """;
    private const string ENDPOINT = "service.php/item";

    public ItemClient(IOptions<CollectiveAccessOptions> options, IHttpClientFactory clientFactory, CollectiveAccessAuth auth)
        : base(options, clientFactory, auth)
    {
    }

    public async Task<Models.GamePackage> GetGamePackage(int id, CancellationToken cancellationToken = default)
    {
        var request = new GraphQLRequest<GetArgs>()
        {
            Query = GET_QUERY,
            Variables = new()
            {
                Id = id,
                Table = Tables.Objects,
                Bundles = new() {
                    BundleCodes.ObjectLabel,
                    BundleCodes.ObjectId,
                    BundleCodes.ObjectDigitalObjectType,
                    BundleCodes.ObjectRepoObjectId,
                    BundleCodes.ObjectFileName
                }
            }
        };

        var response = await PostAuthenticatedAsync<GetArgs, GetRoot<Models.GamePackage>>(ENDPOINT, request, cancellationToken);
        return response.Data.Get;
    }

    public class GetArgs : GraphQLAuthVars
    {
        public int Id { get; set; }
        public string Table { get; set; } = string.Empty;
        public List<string> Bundles { get; set; } = new();
    }

    public class GetRoot<T>
    {
        public T Get { get; set; } = default!;
    }
}
