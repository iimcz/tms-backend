using System.Collections.Concurrent;
using System.Net;
using Grpc.Net.Client;
using Microsoft.Extensions.Options;
using tms_backend.Data.Entities;

namespace tms_backend.Grpc;

/// <summary>
/// Creates and caches gRPC channels to registered game machines. The dial address is the PC's
/// registration source IP plus the shared agent port, and the cache is keyed by device ID.
/// Registrations are immutable (duplicate device IDs are rejected) and deleting one invalidates
/// its channel, so a cached channel can never point at a stale address. Callers resolve the
/// <see cref="RemotePc"/> from the database - the factory itself never touches the database.
/// </summary>
public sealed class GrpcChannelFactory(IOptions<GrpcClientOptions> options) : IDisposable
{
    private readonly ConcurrentDictionary<string, GrpcChannel> _channels = new();

    /// <summary>Returns the cached channel for the PC's device ID, creating it on first use.</summary>
    public GrpcChannel GetChannel(RemotePc pc) =>
        _channels.GetOrAdd(pc.DeviceId, _ => CreateChannel(pc.RegisteredIp, options.Value.AgentPort));

    /// <summary>Drops the cached channel (and closes the connection) when a registration is removed.</summary>
    public void Invalidate(string deviceId)
    {
        if (_channels.TryRemove(deviceId, out var channel))
        {
            channel.Dispose();
        }
    }

    private static GrpcChannel CreateChannel(IPAddress ip, int port) =>
        // UriBuilder brackets IPv6 literals correctly.
        GrpcChannel.ForAddress(new UriBuilder("http", ip.ToString(), port).Uri);

    /// <summary>Disposes all cached channels.</summary>
    public void Dispose()
    {
        foreach (var channel in _channels.Values)
        {
            channel.Dispose();
        }

        _channels.Clear();
    }
}
