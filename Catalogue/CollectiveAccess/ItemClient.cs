using System.Globalization;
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

    /// <summary>Fetches one object with the bundles needed for package URL minting.</summary>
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

    internal async Task<DigitalObject?> GetDigitalObjectAsync(int id, CancellationToken token)
    {
        var request = new GraphQLRequest<GetArgs>
        {
            Query = GET_QUERY,
            Variables = new()
            {
                Id = id,
                Table = Tables.Objects,
                Bundles = [BundleCodes.ObjectFileName, BundleCodes.ObjectDigitalObjectType, BundleCodes.ObjectRepoObjectId],
            },
        };
        var response = await PostAuthenticatedAsync<GetArgs, GetRoot<DigitalObject>>(ENDPOINT, request, token);
        return response.Data?.Get;
    }

    internal async Task<(int Item, int Parent)[]> GetArchiveParentsAsync(IEnumerable<int> itemIds, string table,
        string[] parentTypes, string relationship, CancellationToken token)
    {
        var records = new List<(int Item, int Parent)>();
        var isObject = table == Tables.Objects;
        var joinTable = isObject ? Tables.ObjectOccurrenceRelationships : Tables.OccurrenceRelationships;
        var left = isObject ? BundleCodes.RelatedObjectId : BundleCodes.OccurrenceLeftId;
        var right = isObject ? BundleCodes.RelatedOccurrenceId : BundleCodes.OccurrenceRightId;

        foreach (var batch in itemIds.Distinct().Chunk(32))
        {
            var matches = await BatchAsync<RelationshipList>(batch,
                GetRelationshipsSignature, RelationshipField, new()
                {
                    Table = table, Types = parentTypes, Relationships = [relationship],
                }, token);
            var joinIds = matches.Values.SelectMany(result => result.Relationships ?? [])
                .Select(link => link.Id).Where(id => id > 0).Distinct().ToArray();
            var pairs = await BatchAsync<RelationshipRecord>(joinIds, GetItemsSignature, ItemField,
                new() { Table = joinTable, Bundles = [left, right] }, token);
            foreach (var item in batch)
            {
                if (!matches.TryGetValue(Alias(item), out var match)) continue;
                foreach (var link in match.Relationships ?? [])
                {
                    if (!pairs.TryGetValue(Alias(link.Id), out var pair)) continue;
                    var leftId = pair.Bundles.GetOptionalBundleIntValue(left);
                    var rightId = pair.Bundles.GetOptionalBundleIntValue(right);
                    var parent = leftId == item ? rightId : !isObject && rightId == item ? leftId : null;
                    if (parent > 0) records.Add((item, parent.Value));
                }
            }
        }
        return records.Distinct().ToArray();
    }

    private const string GetRelationshipsSignature = "$jwt: String, $table: String, $types: [String], $relationships: [String]";
    private const string GetItemsSignature = "$jwt: String, $table: String, $bundles: [String]";

    private static string Alias(int id) => "r" + id.ToString(CultureInfo.InvariantCulture);

    private static string RelationshipField(int id) => FormattableString.Invariant(
        $"{Alias(id)}: getRelationships(jwt: $jwt, id: {id}, table: $table, target: \"ca_occurrences\", restrictToTypes: $types, restrictToRelationshipTypes: $relationships) {{ relationships {{ id }} }}");

    private static string ItemField(int id) => FormattableString.Invariant(
        $"{Alias(id)}: get(jwt: $jwt, id: {id}, table: $table, bundles: $bundles) {{ bundles {{ code values {{ value }} }} }}");

    private async Task<Dictionary<string, T>> BatchAsync<T>(int[] ids, string signature, Func<int, string> field,
        ArchiveQueryArgs variables, CancellationToken token) where T : class
    {
        var results = new Dictionary<string, T>();
        foreach (var batch in ids.Chunk(32))
        {
            var request = new GraphQLRequest<ArchiveQueryArgs>
            {
                Query = "query ArchiveLinks(" + signature + ") {\n" + string.Join("\n", batch.Select(field)) + "\n}",
                Variables = variables,
            };
            var response = await PostAuthenticatedAsync<ArchiveQueryArgs, Dictionary<string, T?>>(ENDPOINT, request, token);
            if (response.Data is null) throw new HttpRequestException("CollectiveAccess omitted archive relationships.");
            foreach (var id in batch)
            {
                if (!response.Data.TryGetValue(Alias(id), out var record))
                    throw new HttpRequestException("CollectiveAccess omitted archive relationships.");
                if (record != null) results.Add(Alias(id), record);
            }
        }
        return results;
    }

    private sealed class ArchiveQueryArgs : GraphQLAuthVars
    {
        public required string Table { get; init; }
        public string[]? Types { get; init; }
        public string[]? Relationships { get; init; }
        public string[]? Bundles { get; init; }
    }

    private sealed record RelationshipId(int Id);
    private sealed record RelationshipList(RelationshipId[]? Relationships);
    private sealed record RelationshipRecord(IList<Bundle> Bundles);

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
