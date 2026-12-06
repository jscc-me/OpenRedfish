using OpenRedfish.Core.Discovery;
using OpenRedfish.Core.Errors;

namespace OpenRedfish.Core;

/// <summary>
/// Authenticated lease returned by <see cref="RedfishClient.ConnectAsync"/>. The
/// session owns its client: disposal deletes the server session first (exactly
/// once) and then disposes the handler.
/// </summary>
public sealed class RedfishSession : IRedfishSession
{
    private readonly RedfishClient _client;
    private int _disposed;

    internal RedfishSession(RedfishClient client, Uri sessionUri, RedfishServiceDescription service)
    {
        _client = client;
        SessionUri = sessionUri;
        Service = service;
    }

    public Uri BaseUri => _client.Options.BaseUri;

    public Uri? SessionUri { get; }

    public RedfishServiceDescription Service { get; }

    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public Exception? DisposalError { get; private set; }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            if (SessionUri is { } sessionUri)
            {
                await _client.DeleteSessionAsync(sessionUri, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is RedfishException or OperationCanceledException or ObjectDisposedException)
        {
            DisposalError = ex;
        }
        finally
        {
            _client.ReleaseSession(this);
            await _client.DisposeAsync().ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
        GC.SuppressFinalize(this);
    }
}
