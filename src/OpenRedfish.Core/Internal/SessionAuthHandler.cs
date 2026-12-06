using System.Net.Http;
using OpenRedfish.Core.Discovery;

namespace OpenRedfish.Core.Internal;

/// <summary>
/// Injects the session token only into same-origin requests, and never into the
/// session-creation POST. A cross-origin redirect therefore cannot leak the token.
/// </summary>
internal sealed class SessionAuthHandler : DelegatingHandler
{
    private readonly Uri _origin;
    private string? _token;

    public SessionAuthHandler(Uri origin, HttpMessageHandler innerHandler)
        : base(innerHandler)
    {
        _origin = origin;
    }

    public void SetToken(string? token) => _token = token;

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var token = _token;

        if (!string.IsNullOrEmpty(token) &&
            request.RequestUri is { } uri &&
            RedfishUri.IsSameOrigin(_origin, uri) &&
            !IsSessionCreation(request.Method, uri))
        {
            request.Headers.TryAddWithoutValidation("X-Auth-Token", token);
        }

        return base.SendAsync(request, cancellationToken);
    }

    private static bool IsSessionCreation(HttpMethod method, Uri uri) =>
        method == HttpMethod.Post &&
        uri.AbsolutePath.TrimEnd('/').EndsWith("/SessionService/Sessions", StringComparison.OrdinalIgnoreCase);
}
