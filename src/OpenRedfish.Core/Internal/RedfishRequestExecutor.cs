using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using OpenRedfish.Core.Errors;

namespace OpenRedfish.Core.Internal;

internal sealed record RedfishResponse(
    HttpStatusCode StatusCode,
    HttpResponseHeaders Headers,
    string Body,
    Uri RequestUri)
{
    public bool IsSuccess => (int)StatusCode is >= 200 and <= 299;
}

/// <summary>
/// One HTTP exchange with a per-request timeout. This is the seam the Phase 2 quirk
/// middleware will wrap; this slice deliberately performs single attempts only.
/// </summary>
internal sealed class RedfishRequestExecutor
{
    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;

    public RedfishRequestExecutor(HttpClient http, TimeSpan timeout)
    {
        _http = http;
        _timeout = timeout;
    }

    public async Task<RedfishResponse> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri
            ?? throw new ArgumentException("The request must have an absolute URI.", nameof(request));

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(_timeout);

        try
        {
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token)
                .ConfigureAwait(false);

            var body = await response.Content
                .ReadAsStringAsync(timeoutSource.Token)
                .ConfigureAwait(false);

            return new RedfishResponse(response.StatusCode, response.Headers, body, uri);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new RedfishTransportException(
                $"The request to '{uri}' timed out after {_timeout.TotalSeconds:0.#} seconds.",
                uri,
                isTransient: true);
        }
        catch (HttpRequestException ex)
        {
            throw new RedfishTransportException(
                $"The request to '{uri}' failed: {ex.Message}",
                uri,
                isTransient: true,
                innerException: ex);
        }
    }
}
