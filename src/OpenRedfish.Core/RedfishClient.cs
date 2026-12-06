using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using OpenRedfish.Core.Discovery;
using OpenRedfish.Core.Errors;
using OpenRedfish.Core.Internal;

namespace OpenRedfish.Core;

/// <summary>Default <see cref="IRedfishClient"/>: one destination, one handler, at most one session.</summary>
public sealed class RedfishClient : IRedfishClient
{
    private readonly HttpClient _http;
    private readonly SessionAuthHandler _auth;
    private readonly RedfishRequestExecutor _executor;
    private readonly SemaphoreSlim _discoveryGate = new(1, 1);

    private RedfishServiceDescription? _service;
    private IRedfishSession? _session;
    private int _disposed;

    internal RedfishClient(RedfishConnectionOptions options)
        : this(options, handler: null)
    {
    }

    internal RedfishClient(RedfishConnectionOptions options, HttpMessageHandler? handler)
    {
        Options = options;

        var inner = handler ?? RedfishHttpHandlerFactory.Create(options);
        _auth = new SessionAuthHandler(options.BaseUri, inner);

        _http = new HttpClient(_auth, disposeHandler: true)
        {
            BaseAddress = options.BaseUri,
            Timeout = Timeout.InfiniteTimeSpan,
        };

        _http.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
        _executor = new RedfishRequestExecutor(_http, options.Timeout);
    }

    public RedfishConnectionOptions Options { get; }

    public RedfishServiceDescription? Service => Volatile.Read(ref _service);

    public async Task<RedfishServiceDescription> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var cached = Volatile.Read(ref _service);
        if (cached is not null)
        {
            return cached;
        }

        await _discoveryGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();

            cached = Volatile.Read(ref _service);
            return cached ?? await FetchServiceAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _discoveryGate.Release();
        }
    }

    public async Task<IRedfishSession> ConnectAsync(
        NetworkCredential credential,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(credential);

        if (Volatile.Read(ref _session) is not null)
        {
            throw new InvalidOperationException(
                "This client already owns a session. Create a new client for another session.");
        }

        var (sessionUri, token) = await CreateSessionAsync(credential, cancellationToken).ConfigureAwait(false);

        _auth.SetToken(token);
        Volatile.Write(ref _service, null);

        RedfishServiceDescription service;
        try
        {
            service = await FetchServiceAsync(cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // every failure path must delete the freshly created session
        catch (Exception)
#pragma warning restore CA1031
        {
            try
            {
                await DeleteSessionAsync(sessionUri, CancellationToken.None).ConfigureAwait(false);
            }
            catch (RedfishException)
            {
                // The discovery failure is the primary error; the caller can inspect
                // the server session table if cleanup also failed.
            }
            finally
            {
                _auth.SetToken(null);
            }

            throw;
        }

        var session = new RedfishSession(this, sessionUri, service);
        Volatile.Write(ref _session, session);
        return session;
    }

    internal async Task DeleteSessionAsync(Uri sessionUri, CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(TimeSpan.FromSeconds(5));

        using var request = new HttpRequestMessage(HttpMethod.Delete, sessionUri);
        var response = await _executor.SendAsync(request, timeoutSource.Token).ConfigureAwait(false);

        if ((int)response.StatusCode is 200 or 202 or 204 or 401 or 403 or 404)
        {
            return;
        }

        throw CreateException(response);
    }

    internal void ReleaseSession(IRedfishSession session)
    {
        if (ReferenceEquals(Volatile.Read(ref _session), session))
        {
            Volatile.Write(ref _session, null);
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return ValueTask.CompletedTask;
        }

        _http.Dispose();
        _discoveryGate.Dispose();
        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
        GC.SuppressFinalize(this);
    }

    private async Task<RedfishServiceDescription> FetchServiceAsync(CancellationToken cancellationToken)
    {
        var uri = RedfishUri.ServiceRootUri(Options.BaseUri);

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        var response = await _executor.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccess)
        {
            throw CreateException(response);
        }

        using var document = ParseJson(response, uri);
        var root = ServiceRootMapper.Map(document.RootElement, Options.BaseUri);
        var description = new RedfishServiceDescription(Options.BaseUri, uri, root);

        Volatile.Write(ref _service, description);
        return description;
    }

    private async Task<(Uri SessionUri, string Token)> CreateSessionAsync(
        NetworkCredential credential,
        CancellationToken cancellationToken)
    {
        var uri = new Uri(Options.BaseUri, "/redfish/v1/SessionService/Sessions");
        var payload = JsonSerializer.Serialize(new
        {
            UserName = credential.UserName,
            Password = credential.Password,
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };

        var response = await _executor.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if ((int)response.StatusCode is not (200 or 201))
        {
            throw CreateException(response);
        }

        string? token = null;
        if (response.Headers.TryGetValues("X-Auth-Token", out var tokens))
        {
            token = tokens.FirstOrDefault();
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            throw new RedfishProtocolException(
                "The service created a session but returned no X-Auth-Token header.",
                (int)response.StatusCode,
                requestUri: uri,
                responseBody: Truncate(response.Body, 512));
        }

        var sessionUri = ResolveSessionUri(response, uri);
        if (sessionUri is null)
        {
            throw new RedfishProtocolException(
                "The service created a session but exposed no Location, @odata.id or Id, so it cannot be deleted deterministically.",
                (int)response.StatusCode,
                requestUri: uri,
                responseBody: Truncate(response.Body, 512));
        }

        if (!RedfishUri.IsSameOrigin(Options.BaseUri, sessionUri))
        {
            throw new RedfishProtocolException(
                $"The service returned a cross-origin session URI '{sessionUri}'; refusing to send the token to another origin.",
                (int)response.StatusCode,
                requestUri: uri,
                responseBody: Truncate(response.Body, 512));
        }

        return (sessionUri, token);
    }

    private Uri? ResolveSessionUri(RedfishResponse response, Uri requestUri)
    {
        if (response.Headers.Location is { } location)
        {
            if (location.IsAbsoluteUri)
            {
                return location;
            }

            if (Uri.TryCreate(requestUri, location, out var resolved))
            {
                return resolved;
            }
        }

        if (string.IsNullOrWhiteSpace(response.Body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(response.Body, new JsonDocumentOptions
            {
                MaxDepth = Options.MaxJsonDepth,
                AllowTrailingCommas = true,
            });

            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (root.TryGetProperty("@odata.id", out var odataId) && odataId.ValueKind == JsonValueKind.String)
            {
                return RedfishUri.TryResolve(Options.BaseUri, odataId.GetString());
            }

            if (root.TryGetProperty("Id", out var id) && id.ValueKind == JsonValueKind.String)
            {
                return new Uri(
                    Options.BaseUri,
                    $"/redfish/v1/SessionService/Sessions/{Uri.EscapeDataString(id.GetString()!)}");
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    private JsonDocument ParseJson(RedfishResponse response, Uri uri)
    {
        try
        {
            return JsonDocument.Parse(response.Body, new JsonDocumentOptions
            {
                MaxDepth = Options.MaxJsonDepth,
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
        }
        catch (JsonException ex)
        {
            throw new RedfishProtocolException(
                $"The response from '{uri}' was not valid JSON.",
                (int)response.StatusCode,
                requestUri: uri,
                responseBody: Truncate(response.Body, 512),
                innerException: ex);
        }
    }

    private static RedfishException CreateException(RedfishResponse response)
    {
        var (messageId, message) = RedfishError.Parse(response.Body);
        var status = (int)response.StatusCode;
        var detail = message ?? $"HTTP {status}";
        var body = Truncate(response.Body, 1024);

        if (status is 401 or 403)
        {
            return new RedfishAuthenticationException(
                $"Authentication failed for '{response.RequestUri}': {detail}",
                status,
                messageId,
                response.RequestUri,
                body);
        }

        return new RedfishException(
            $"'{response.RequestUri}' returned {detail}",
            status,
            messageId,
            response.RequestUri,
            body,
            isTransient: status is 429 or >= 500);
    }

    private static string? Truncate(string? value, int maxLength) =>
        value is null || value.Length <= maxLength ? value : value[..maxLength];

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
}
