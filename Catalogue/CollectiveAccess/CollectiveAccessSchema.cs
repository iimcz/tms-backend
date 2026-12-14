using System.Text.Json.Nodes;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>Introspects the CollectiveAccess GraphQL schema and compacts it into a model-facing JSON shape (jwt args stripped).</summary>
internal static class CollectiveAccessSchema
{
    public const string IntrospectionQuery = """
        query CatalogueSchema {
          __schema {
            queryType { name }
            types {
              kind name
              fields {
                name description
                args { name description type { ...TypeRef } }
                type { ...TypeRef }
              }
              inputFields { name type { ...TypeRef } }
              interfaces { name }
              possibleTypes { name }
              enumValues { name }
            }
          }
        }
        fragment TypeRef on __Type {
          kind name ofType { kind name ofType { kind name ofType { kind name
            ofType { kind name ofType { kind name ofType { kind name } } }
          } } }
        }
        """;

    public static JsonObject? QuerySchema(string body)
    {
        var schema = JsonNode.Parse(body)?["data"]?["__schema"];
        if (schema?["queryType"]?["name"]?.GetValue<string>() is not { } queryRoot ||
            schema["types"] is not JsonArray allTypes)
            return null;

        var types = allTypes.OfType<JsonObject>().ToDictionary(type =>
            type["name"]?.GetValue<string>() ?? throw new InvalidDataException("Invalid schema type."));
        if (!types.ContainsKey(queryRoot)) return null;

        var reachable = new HashSet<string>();
        var pending = new Queue<string>();
        pending.Enqueue(queryRoot);
        var queryTypes = new JsonArray();
        while (pending.TryDequeue(out var name))
        {
            if (!reachable.Add(name) || !types.TryGetValue(name, out var type)) continue;

            if (type["fields"] is JsonArray fields)
                foreach (var field in fields.OfType<JsonObject>())
                    if (field["args"] is JsonArray args)
                        for (var index = args.Count - 1; index >= 0; index--)
                            if (args[index]?["name"]?.GetValue<string>() == "jwt") args.RemoveAt(index);

            CompactType(type, pending);
            queryTypes.Add(type.DeepClone());
        }

        return new JsonObject { ["queryType"] = queryRoot, ["types"] = queryTypes };
    }

    private static void CompactType(JsonObject type, Queue<string> pending)
    {
        foreach (var group in new[] { "interfaces", "possibleTypes", "fields", "inputFields" })
        {
            if (type[group] is not JsonArray entries)
            {
                type.Remove(group);
                continue;
            }
            if (group is "interfaces" or "possibleTypes")
            {
                var names = entries.OfType<JsonObject>().Select(entry => (JsonNode?)JsonValue.Create(TypeName(entry, pending)));
                type[group] = new JsonArray(names.ToArray());
                continue;
            }
            foreach (var entry in entries.OfType<JsonObject>())
            {
                CompactField(entry, pending);
                if (entry["args"] is JsonArray args)
                {
                    foreach (var argument in args.OfType<JsonObject>())
                        CompactField(argument, pending);
                    if (args.Count == 0) entry.Remove("args");
                }
            }
        }
        if (type["enumValues"] is not JsonArray) type.Remove("enumValues");
    }

    private static void CompactField(JsonObject field, Queue<string> pending)
    {
        if (field["description"] == null) field.Remove("description");
        if (field["type"] is { } reference) field["type"] = TypeName(reference, pending);
    }

    private static string TypeName(JsonNode reference, Queue<string> pending)
    {
        if (reference["ofType"] is { } inner)
        {
            var name = TypeName(inner, pending);
            return reference["kind"]?.GetValue<string>() == "NON_NULL" ? name + "!" : "[" + name + "]";
        }

        var typeName = reference["name"]?.GetValue<string>() ?? throw new InvalidDataException("Invalid schema type.");
        pending.Enqueue(typeName);
        return typeName;
    }
}
