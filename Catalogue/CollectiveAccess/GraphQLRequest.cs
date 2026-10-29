namespace tms_backend.Catalogue.CollectiveAccess;

public class GraphQLRequest<T>
{
    public string Query { get; set; } = string.Empty;
    public T Variables { get; set; } = default!;
}

public class GraphQLAuthVars
{
    public string Jwt { get; set; } = string.Empty;
}
