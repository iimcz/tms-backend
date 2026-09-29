namespace tms_backend.Grpc;

/// <summary>
/// Configuration (bound from the <c>Grpc</c> section) describing the gRPC endpoints this
/// service can call.
/// </summary>
public sealed class GrpcClientOptions
{
    public const string SectionName = "Grpc";

    /// <summary>Logical node name -> gRPC address, e.g. "pc-01" -> "https://pc-01:5001".</summary>
    public Dictionary<string, string> Nodes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
