using OpenRedfish.Core.Discovery;

namespace OpenRedfish.Core;

/// <summary>
/// An authenticated Redfish session. Disposal deletes the server session exactly
/// once; a session that cannot be deleted records <see cref="DisposalError"/>
/// rather than hiding the failure.
/// </summary>
public interface IRedfishSession : IAsyncDisposable, IDisposable
{
    Uri BaseUri { get; }

    Uri? SessionUri { get; }

    RedfishServiceDescription Service { get; }

    bool IsDisposed { get; }

    Exception? DisposalError { get; }
}
