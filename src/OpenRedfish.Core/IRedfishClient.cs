using System.Net;
using OpenRedfish.Core.Discovery;

namespace OpenRedfish.Core;

/// <summary>
/// One destination service. Discovery may be performed anonymously; Connect adds
/// a server session and returns the authenticated lease.
/// </summary>
public interface IRedfishClient : IAsyncDisposable, IDisposable
{
    RedfishConnectionOptions Options { get; }

    /// <summary>Cached service description, or null before the first discovery.</summary>
    RedfishServiceDescription? Service { get; }

    /// <summary>GET /redfish/v1 and map it. Safe to call repeatedly; the result is cached per client.</summary>
    Task<RedfishServiceDescription> DiscoverAsync(CancellationToken cancellationToken = default);

    /// <summary>Create a server session, discover the root with the token, and return the lease.</summary>
    Task<IRedfishSession> ConnectAsync(NetworkCredential credential, CancellationToken cancellationToken = default);
}
