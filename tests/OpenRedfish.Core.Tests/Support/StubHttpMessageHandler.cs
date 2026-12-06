using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text;

namespace OpenRedfish.Core.Tests.Support;

internal sealed record RecordedRequest(
    HttpMethod Method,
    Uri Uri,
    string Body,
    IReadOnlyDictionary<string, string> Headers);

/// <summary>Queued-response handler. Records requests before the client disposes them.</summary>
internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly ConcurrentQueue<Func<RecordedRequest, HttpResponseMessage>> _responses = new();

    public List<RecordedRequest> Requests { get; } = [];

    public StubHttpMessageHandler Enqueue(Func<RecordedRequest, HttpResponseMessage> responder)
    {
        _responses.Enqueue(responder);
        return this;
    }

    public StubHttpMessageHandler Enqueue(HttpResponseMessage response) =>
        Enqueue(_ => response);

    public static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var headers = request.Headers.ToDictionary(
            header => header.Key,
            header => string.Join(",", header.Value),
            StringComparer.OrdinalIgnoreCase);

        var body = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        var recorded = new RecordedRequest(
            request.Method,
            request.RequestUri!,
            body,
            headers);

        Requests.Add(recorded);

        if (!_responses.TryDequeue(out var responder))
        {
            throw new InvalidOperationException(
                $"No stub response queued for {request.Method} {request.RequestUri}.");
        }

        return responder(recorded);
    }
}
