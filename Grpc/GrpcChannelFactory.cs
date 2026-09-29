using System.Collections.Concurrent;
using Grpc.Net.Client;
using Microsoft.Extensions.Options;

namespace tms_backend.Grpc;

/// <summary>
/// Creates and caches gRPC channels to the game machines (and any other services) this backend
/// orchestrates. The gRPC contracts are not finalized yet; once the .proto files are agreed
/// on, generate the client stubs and either resolve channels through this factory or register
/// typed clients via <c>services.AddGrpcClient&lt;TClient&gt;(...)</c>.
/// </summary>
public sealed class GrpcChannelFactory(IOptions<GrpcClientOptions> options) : IDisposable
{
    private readonly ConcurrentDictionary<string, GrpcChannel> _channels = new();

    public GrpcChannel GetChannel(string nodeName)
    {
        var nodes = options.Value.Nodes;
        if (!nodes.TryGetValue(nodeName, out var address))
        {
            throw new InvalidOperationException(
                $"Unknown gRPC node '{nodeName}'. Add it to the Grpc:Nodes configuration section.");
        }

        return _channels.GetOrAdd(nodeName, _ => GrpcChannel.ForAddress(address));
    }

    public IReadOnlyCollection<string> GetNodeNames() => options.Value.Nodes.Keys;

    public void Dispose()
    {
        foreach (var channel in _channels.Values)
        {
            channel.Dispose();
        }

        _channels.Clear();
    }
}
