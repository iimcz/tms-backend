using System.ComponentModel.DataAnnotations;

namespace tms_backend.Grpc;

/// <summary>gRPC client settings, bound from the <c>Grpc</c> configuration section.</summary>
public sealed class GrpcClientOptions
{
    public const string SectionName = "Grpc";

    /// <summary>
    /// Port every TMS agent listens on for gRPC. Dial addresses come from PC registrations
    /// (source IP), so only the shared port is configurable. Plain HTTP for now - revisit the
    /// scheme together with the agent's TLS story once the gRPC contract is implemented.
    /// </summary>
    [Range(1, 65535)]
    public int AgentPort { get; set; } = 6001;
}
