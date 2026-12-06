using System.Net;
using System.Net.Http;
using OpenRedfish.Core.Errors;
using OpenRedfish.Core.Tests.Support;
using Xunit;

namespace OpenRedfish.Core.Tests;

public sealed class RedfishSessionTests
{
    private static readonly Uri Origin = new("https://bmc.example.test/");

    [Fact]
    public async Task Connect_creates_a_session_then_discovers_with_the_token()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(SessionCreated("token-123", "/redfish/v1/SessionService/Sessions/S1"))
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.OK, Fixture("service-root.json")))
            .Enqueue(_ => new HttpResponseMessage(HttpStatusCode.NoContent));

        using var client = RedfishClientFactory.Create(Options(), handler);
        var session = await client.ConnectAsync(
            new NetworkCredential("admin", "secret"),
            TestContext.Current.CancellationToken);

        Assert.Equal("https://bmc.example.test/redfish/v1/SessionService/Sessions/S1", session.SessionUri!.AbsoluteUri);
        Assert.True(session.Service.Capabilities.SelectQuery);
        Assert.Equal(HttpMethod.Post, handler.Requests[0].Method);
        Assert.False(handler.Requests[0].Headers.ContainsKey("X-Auth-Token"));
        Assert.Contains("\"UserName\":\"admin\"", handler.Requests[0].Body, StringComparison.Ordinal);
        Assert.Contains("\"Password\":\"secret\"", handler.Requests[0].Body, StringComparison.Ordinal);
        Assert.Equal("token-123", handler.Requests[1].Headers["X-Auth-Token"]);

        session.Dispose();

        Assert.True(session.IsDisposed);
        Assert.Null(session.DisposalError);
        Assert.Equal(HttpMethod.Delete, handler.Requests[2].Method);
        Assert.Equal("token-123", handler.Requests[2].Headers["X-Auth-Token"]);

        session.Dispose();
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task Dispose_tolerates_already_deleted_session()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(SessionCreated("token-123", "/redfish/v1/SessionService/Sessions/S1"))
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.OK, Fixture("service-root.json")))
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.NotFound, "{}"));

        using var client = RedfishClientFactory.Create(Options(), handler);
        var session = await client.ConnectAsync(
            new NetworkCredential("admin", "secret"),
            TestContext.Current.CancellationToken);

        session.Dispose();

        Assert.True(session.IsDisposed);
        Assert.Null(session.DisposalError);
    }

    [Fact]
    public async Task Dispose_records_a_server_failure()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(SessionCreated("token-123", "/redfish/v1/SessionService/Sessions/S1"))
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.OK, Fixture("service-root.json")))
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.InternalServerError, "{}"));

        using var client = RedfishClientFactory.Create(Options(), handler);
        var session = await client.ConnectAsync(
            new NetworkCredential("admin", "secret"),
            TestContext.Current.CancellationToken);

        session.Dispose();

        Assert.True(session.IsDisposed);
        Assert.NotNull(session.DisposalError);
    }

    [Fact]
    public async Task Discovery_failure_after_login_deletes_the_session()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(SessionCreated("token-123", "/redfish/v1/SessionService/Sessions/S1"))
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.InternalServerError, "{}"))
            .Enqueue(_ => new HttpResponseMessage(HttpStatusCode.NoContent));

        using var client = RedfishClientFactory.Create(Options(), handler);
        var exception = await Assert.ThrowsAsync<RedfishException>(
            () => client.ConnectAsync(
                new NetworkCredential("admin", "secret"),
                TestContext.Current.CancellationToken));

        Assert.Equal(500, exception.StatusCode);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(HttpMethod.Delete, handler.Requests[2].Method);
        Assert.Equal("token-123", handler.Requests[2].Headers["X-Auth-Token"]);
    }

    [Fact]
    public async Task Session_without_a_token_is_rejected()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(_ => StubHttpMessageHandler.Json(HttpStatusCode.Created, "{}"));

        using var client = RedfishClientFactory.Create(Options(), handler);
        await Assert.ThrowsAsync<RedfishProtocolException>(
            () => client.ConnectAsync(
                new NetworkCredential("admin", "secret"),
                TestContext.Current.CancellationToken));

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Session_without_a_deletable_uri_is_rejected()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(_ =>
            {
                var response = StubHttpMessageHandler.Json(HttpStatusCode.Created, "{}");
                response.Headers.TryAddWithoutValidation("X-Auth-Token", "token-123");
                return response;
            });

        using var client = RedfishClientFactory.Create(Options(), handler);
        await Assert.ThrowsAsync<RedfishProtocolException>(
            () => client.ConnectAsync(
                new NetworkCredential("admin", "secret"),
                TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Bad_credentials_map_to_authentication_exception()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.Unauthorized, "{}"));

        using var client = RedfishClientFactory.Create(Options(), handler);
        await Assert.ThrowsAsync<RedfishAuthenticationException>(
            () => client.ConnectAsync(
                new NetworkCredential("admin", "wrong"),
                TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Second_connect_is_rejected()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(SessionCreated("token-123", "/redfish/v1/SessionService/Sessions/S1"))
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.OK, Fixture("service-root.json")))
            .Enqueue(_ => new HttpResponseMessage(HttpStatusCode.NoContent));

        using var client = RedfishClientFactory.Create(Options(), handler);
        var session = await client.ConnectAsync(
            new NetworkCredential("admin", "secret"),
            TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.ConnectAsync(
                new NetworkCredential("admin", "secret"),
                TestContext.Current.CancellationToken));

        session.Dispose();
    }

    private static Func<RecordedRequest, HttpResponseMessage> SessionCreated(string token, string location) =>
        _ =>
        {
            var response = StubHttpMessageHandler.Json(HttpStatusCode.Created, """{ "Id": "S1", "UserName": "admin" }""");
            response.Headers.TryAddWithoutValidation("X-Auth-Token", token);
            response.Headers.Location = new Uri(location, UriKind.Relative);
            return response;
        };

    private static RedfishConnectionOptions Options() => new()
    {
        BaseUri = Origin,
        Timeout = TimeSpan.FromSeconds(5),
    };

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(TestPaths.FixturesDirectory, name));
}
