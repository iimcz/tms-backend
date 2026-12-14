using System.Text.Json;
using System.Text.Json.Nodes;
using tms_backend.Catalogue.CollectiveAccess;

namespace tms_backend.Chat;

/// <summary>
/// MCP/chat tools exposing read-only CollectiveAccess access: schema discovery and arbitrary
/// validated queries (mutations, the <c>jwt</c> argument and introspection are rejected).
/// </summary>
internal sealed class CollectiveAccessTools(CollectiveAccessGraphQLClient client)
{
    public const string Scope = "archive:read";
    public const string GetSchema = "collectiveaccess_get_schema";
    public const string Query = "collectiveaccess_query";
    private const int MaxVariablesLength = 16_384;

    public static IReadOnlyList<ToolDefinition> Definitions { get; } =
    [
        new(GetSchema, "Discover the available CollectiveAccess GraphQL query schemas. Omit endpoint to list all four " +
            "schemas, or select an endpoint to inspect just that schema.", InputSchema(query: false), Scope),
        new(Query, "Read CollectiveAccess catalogue records with one GraphQL query. Use search for record searches, " +
            "item for records and relationships, schema for catalogue tables and bundles, and browse for facets and " +
            "browse results. Request small result sets with pagination. TMS supplies authentication.",
            InputSchema(query: true), Scope),
    ];

    public async Task<ToolResult> CallAsync(string name, JsonElement input, CancellationToken token)
    {
        var executesQuery = name == Query;
        if (input.ValueKind == JsonValueKind.Null && !executesQuery)
            return await GetSchemasAsync(null, token);
        if (input.ValueKind != JsonValueKind.Object)
            return ToolResult.Error("The tool expects a JSON object.");

        string? endpoint = null;
        string? query = null;
        JsonElement? variables = null;
        var fields = new HashSet<string>();
        foreach (var field in input.EnumerateObject())
        {
            if (!fields.Add(field.Name)) return ToolResult.Error("Tool arguments must be unique.");
            switch (field.Name)
            {
                case "endpoint" when field.Value.ValueKind == JsonValueKind.String:
                    endpoint = field.Value.GetString();
                    if (endpoint == null || !CollectiveAccessGraphQLClient.SupportsEndpoint(endpoint))
                        return ToolResult.Error("Choose a CollectiveAccess endpoint from collectiveaccess_get_schema.");
                    break;
                case "query" when executesQuery && field.Value.ValueKind == JsonValueKind.String:
                    query = field.Value.GetString();
                    break;
                case "variables" when executesQuery && field.Value.ValueKind == JsonValueKind.Object:
                    if (field.Value.GetRawText().Length > MaxVariablesLength)
                        return ToolResult.Error("The GraphQL variables exceed the size limit.");
                    variables = field.Value;
                    break;
                default:
                    return ToolResult.Error("The tool arguments do not match the schema.");
            }
        }

        if (!executesQuery) return await GetSchemasAsync(endpoint, token);
        if (endpoint == null || string.IsNullOrWhiteSpace(query))
            return ToolResult.Error("Supply an endpoint and a GraphQL query.");
        if (ReadOnlyGraphQL.Validate(query, out var selections) is { } validationError)
            return ToolResult.Error(validationError);

        try
        {
            var reply = await client.QueryAsync(endpoint, query, variables, token);
            return reply.Body is { } body
                ? new(Text: body, Catalogue: new(endpoint, selections!), Failed: reply.IsError)
                : ToolResult.Error("CollectiveAccess did not return a GraphQL JSON response.");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return ToolResult.Error("The CollectiveAccess query timed out.");
        }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            return ToolResult.Error("The CollectiveAccess response exceeds the size limit. Request fewer records or fields.");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidDataException)
        {
            return ToolResult.Error("The CollectiveAccess request failed.");
        }
    }

    private async Task<ToolResult> GetSchemasAsync(string? endpoint, CancellationToken token)
    {
        IEnumerable<string> endpoints = endpoint == null ? CollectiveAccessGraphQLClient.Endpoints : [endpoint];
        var schemas = await Task.WhenAll(endpoints.Select(async name =>
        {
            try
            {
                var response = await client.IntrospectAsync(name, CollectiveAccessSchema.IntrospectionQuery, token);
                if (!response.IsError && response.Body is { } body && CollectiveAccessSchema.QuerySchema(body) is { } schema)
                    return (Name: name, Schema: schema, Failed: false);
            }
            catch (Exception e) when (!token.IsCancellationRequested &&
                e is HttpRequestException or JsonException or InvalidOperationException or ArgumentException or
                    InvalidDataException or OperationCanceledException)
            {
                // A failed endpoint still appears in discovery alongside the schemas that were retrieved.
            }
            return (Name: name, Schema: new JsonObject { ["error"] = "The CollectiveAccess query schema is unavailable." },
                Failed: true);
        }));

        if (endpoint != null)
            return new(Text: schemas[0].Schema.ToJsonString(), Failed: schemas[0].Failed);
        var result = new JsonObject();
        foreach (var schema in schemas) result.Add(schema.Name, schema.Schema);
        return new(Text: result.ToJsonString(), Failed: schemas.All(schema => schema.Failed));
    }

    private static JsonElement InputSchema(bool query)
    {
        var properties = new Dictionary<string, object>
        {
            ["endpoint"] = new { type = "string", @enum = CollectiveAccessGraphQLClient.Endpoints },
        };
        if (query)
        {
            properties.Add("query", new { type = "string", minLength = 1, maxLength = ReadOnlyGraphQL.MaxQueryLength });
            properties.Add("variables", new { type = "object" });
        }
        return JsonSerializer.SerializeToElement(new
        {
            type = "object", properties, additionalProperties = false,
            required = query ? new[] { "endpoint", "query" } : [],
        });
    }
}
