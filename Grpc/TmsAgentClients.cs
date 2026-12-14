using tms_backend.Data.Entities;

namespace tms_backend.Grpc;

/// <summary>
/// Creates TmsAgent client stubs for registered PCs. Stubs are cheap wrappers around the
/// cached channels from <see cref="GrpcChannelFactory"/>; create one per call site.
/// </summary>
public sealed class TmsAgentClients(GrpcChannelFactory channelFactory)
{
    /// <summary>Creates a client stub for the given PC over its cached channel.</summary>
    public TmsAgent.TmsAgentClient For(RemotePc pc) => new(channelFactory.GetChannel(pc));
}
