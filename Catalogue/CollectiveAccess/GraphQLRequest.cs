namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>GraphQL request envelope; variables always carry the auth JWT for authenticated endpoints.</summary>
public class GraphQLRequest<T>
{
    public string Query { get; set; } = string.Empty;
    public T Variables { get; set; } = default!;
}

/// <summary>Base variables type adding the <c>jwt</c> argument TMS injects server-side.</summary>
public class GraphQLAuthVars
{
    public string Jwt { get; set; } = string.Empty;
}
