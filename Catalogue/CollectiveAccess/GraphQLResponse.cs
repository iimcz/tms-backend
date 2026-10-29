using System.Text.Json.Nodes;

namespace tms_backend.Catalogue.CollectiveAccess;

public class GraphQLResponse<T>
{
    public bool Ok { get; set; }
    public T Data { get; set; } = default!;
    public JsonArray Errors { get; set; } = new();
}
