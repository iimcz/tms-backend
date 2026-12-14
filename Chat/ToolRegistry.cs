using System.Text.Json;
using tms_backend.Catalogue.CollectiveAccess;

namespace tms_backend.Chat;

internal sealed record ToolDefinition(string Name, string Description, JsonElement InputSchema, string Scope);
internal sealed record ToolCaller(Guid UserId, Guid? ConversationId, IReadOnlyCollection<string> Scopes,
    int[]? ArchiveObjectIds = null);

internal sealed record CatalogueQuery(string Endpoint, GraphQLSelections Selections);

internal sealed record ToolResult(ToolReply? Document = null, string? Text = null, CatalogueQuery? Catalogue = null,
    bool Failed = false)
{
    public bool IsError => Document?.IsError ?? Failed;
    public static ToolResult Error(string message) => new(Text: message, Failed: true);
}

/// <summary>Routes tool listing/calls to the document and CollectiveAccess tools based on the caller's scopes.</summary>
internal sealed class ToolRegistry(DocumentTools documents, CollectiveAccessTools catalogue)
{
    public IEnumerable<ToolDefinition> List(ToolCaller caller) => documents.List(caller)
        .Concat(CollectiveAccessTools.Definitions.Where(tool => caller.Scopes.Contains(tool.Scope)));

    public async Task<ToolResult> CallAsync(ToolCaller caller, string name, JsonElement input, CancellationToken token)
    {
        var tool = List(caller).FirstOrDefault(candidate => candidate.Name == name);
        if (tool == null) return new(Document: new("The tool is unavailable.", [], IsError: true));

        return tool.Scope == CollectiveAccessTools.Scope
            ? await catalogue.CallAsync(name, input, token)
            : new(Document: await documents.CallAsync(caller, name, input, token));
    }
}
