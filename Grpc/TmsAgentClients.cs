using tms_backend.Data.Entities;

namespace tms_backend.Grpc;

/// <summary>
/// Creates TmsAgent client stubs for registered PCs. Stubs are cheap wrappers around the
/// cached channels from <see cref="GrpcChannelFactory"/>; create one per call site.
/// </summary>
public sealed class TmsAgentClients(GrpcChannelFactory channelFactory)
{
    public TmsAgent.TmsAgentClient For(RemotePc pc) => new(channelFactory.GetChannel(pc));
}
