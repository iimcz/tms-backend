using System.Text.Json;
using tms_backend.Catalogue.CollectiveAccess;

namespace tms_backend.Chat;

/// <summary>Extracts cited CollectiveAccess record IDs from a GraphQL response, matched against the query's selections.</summary>
internal static class CollectiveAccessEvidence
{
    public static int?[] Read(CatalogueQuery query, string body)
    {
        if (query.Endpoint == "schema") return [];

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("data", out var data)) return [];

            var matches = new HashSet<int?>();
            foreach (var (name, value, children) in Fields(data, query.Selections.Query, query.Selections))
            {
                if (name == "__typename") continue;
                if (query.Endpoint == "item")
                {
                    AddRecord(value, children, query.Selections, matches);
                }
                else if (name == "exists")
                {
                    foreach (var (field, rows, rowFields) in Fields(value, children, query.Selections))
                        if (field == "values" && rows.ValueKind == JsonValueKind.Array)
                            foreach (var row in rows.EnumerateArray())
                                AddRecord(row, rowFields, query.Selections, matches, existence: true);
                }
                else
                {
                    AddSearchResults(value, children, query.Selections, matches);
                }
            }

            return matches.Count > 6 ? [.. matches.Where(id => id.HasValue).Take(6), null] : [.. matches];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static void AddSearchResults(JsonElement value, List<GraphQLSelection> selection, GraphQLSelections shape,
        HashSet<int?> matches)
    {
        foreach (var (name, field, children) in Fields(value, selection, shape))
        {
            if (name is "count" or "item_count" && PositiveInteger(field) is not null)
                matches.Add(null);
            if (field.ValueKind != JsonValueKind.Array) continue;
            if (name == "results")
            {
                foreach (var group in field.EnumerateArray()) AddSearchResults(group, children, shape, matches);
            }
            else if (name is "result" or "items")
            {
                foreach (var item in field.EnumerateArray()) AddRecord(item, children, shape, matches);
            }
        }
    }

    private static void AddRecord(JsonElement value, List<GraphQLSelection> selection, GraphQLSelections shape,
        HashSet<int?> matches, bool existence = false)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray()) AddRecord(item, selection, shape, matches, existence);
            return;
        }

        var fields = Fields(value, selection, shape).ToArray();
        foreach (var (name, field, _) in fields)
        {
            if (name == "id" && PositiveInteger(field) is { } id)
            {
                matches.Add(id);
                return;
            }
        }
        if (fields.Any(field => (!existence || field.Name is "ids" or "idno" or "idnos") &&
                HasValue(field.Name, field.Value, field.Children, shape)))
            matches.Add(null);
    }

    private static bool HasValue(string name, JsonElement value, List<GraphQLSelection> children,
        GraphQLSelections shape) => name is not ("__typename" or "table" or "identifier" or "id") &&
        (value.ValueKind switch
        {
            JsonValueKind.Object => Fields(value, children, shape).Any(field =>
                PositiveInteger(field.Value) is not null && field.Name == "id" ||
                HasValue(field.Name, field.Value, field.Children, shape)),
            JsonValueKind.Array => value.EnumerateArray().Any(item => HasValue(name, item, children, shape)),
            JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
            JsonValueKind.Number when name == "ids" => PositiveInteger(value) is not null,
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => true,
            _ => false,
        });

    private static int? PositiveInteger(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var id) && id > 0 ? id : null;

    private static IEnumerable<(string Name, JsonElement Value, List<GraphQLSelection> Children)> Fields(
        JsonElement element, List<GraphQLSelection> selection, GraphQLSelections shape)
    {
        if (element.ValueKind != JsonValueKind.Object) yield break;

        var pending = new Queue<GraphQLSelection>(selection);
        var expanded = new HashSet<string>();
        while (pending.TryDequeue(out var field))
        {
            if (field.ResponseKey is { } key)
            {
                if (element.TryGetProperty(key, out var value)) yield return (field.Name, value, field.Children);
            }
            else if (expanded.Add(field.Name) && shape.Fragments.TryGetValue(field.Name, out var fragment))
            {
                foreach (var entry in fragment) pending.Enqueue(entry);
            }
        }
    }
}
