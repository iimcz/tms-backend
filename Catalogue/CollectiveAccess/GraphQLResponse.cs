using System.Text.Json.Nodes;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>GraphQL response envelope; <see cref="Errors"/> is non-empty when <see cref="Ok"/> is false.</summary>
public class GraphQLResponse<T>
{
    public bool Ok { get; set; }
    public T Data { get; set; } = default!;
    public JsonArray Errors { get; set; } = new();
}
