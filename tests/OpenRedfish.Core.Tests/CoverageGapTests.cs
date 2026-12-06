using System.Net;
using System.Net.Http;
using System.Text.Json;
using OpenRedfish.Core.Discovery;
using OpenRedfish.Core.Errors;
using OpenRedfish.Core.Models;
using OpenRedfish.Core.Tests.Support;
using Xunit;

namespace OpenRedfish.Core.Tests;

public sealed class FactoryAndTransportTests
{
    private static readonly Uri Origin = new("https://bmc.example.test/");

    [Fact]
    public void Factory_creates_clients_with_default_and_skipping_handlers()
    {
        var factory = new RedfishClientFactory();

        using var plain = factory.Create(new RedfishConnectionOptions { BaseUri = Origin });
        using var skipping = factory.Create(new RedfishConnectionOptions
        {
            BaseUri = Origin,
            SkipCertificateCheck = true,
        });

        Assert.Equal("https://bmc.example.test/", plain.Options.BaseUri.AbsoluteUri);
        Assert.Equal("https://bmc.example.test/", skipping.Options.BaseUri.AbsoluteUri);
    }

    [Fact]
    public void Factory_rejects_bad_timeouts_and_user_agents()
    {
        var factory = new RedfishClientFactory();

        Assert.Throws<ArgumentOutOfRangeException>(() => factory.Create(new RedfishConnectionOptions
        {
            BaseUri = Origin,
            Timeout = TimeSpan.Zero,
        }));

        Assert.Throws<ArgumentOutOfRangeException>(() => factory.Create(new RedfishConnectionOptions
        {
            BaseUri = Origin,
            Timeout = TimeSpan.FromHours(1),
        }));

        Assert.Throws<ArgumentException>(() => factory.Create(new RedfishConnectionOptions
        {
            BaseUri = Origin,
            UserAgent = " ",
        }));
    }

    [Fact]
    public async Task Timeout_maps_to_a_transport_exception()
    {
        using var client = RedfishClientFactory.Create(
            new RedfishConnectionOptions
            {
                BaseUri = Origin,
                Timeout = TimeSpan.FromMilliseconds(50),
            },
            new HangingHandler());

        var exception = await Assert.ThrowsAsync<RedfishTransportException>(
            () => client.DiscoverAsync(TestContext.Current.CancellationToken));

        Assert.True(exception.IsTransient);
    }

    [Fact]
    public async Task Connection_failure_maps_to_a_transport_exception()
    {
        using var client = RedfishClientFactory.Create(
            new RedfishConnectionOptions { BaseUri = Origin },
            new ThrowingHandler());

        var exception = await Assert.ThrowsAsync<RedfishTransportException>(
            () => client.DiscoverAsync(TestContext.Current.CancellationToken));

        Assert.True(exception.IsTransient);
        Assert.NotNull(exception.InnerException);
    }

    [Fact]
    public async Task Disposed_client_rejects_operations_and_is_idempotent()
    {
        var client = RedfishClientFactory.Create(
            new RedfishConnectionOptions { BaseUri = Origin },
            new StubHttpMessageHandler());

        client.Dispose();
        client.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => client.DiscoverAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Error_bodies_that_are_not_json_still_produce_an_exception()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.InternalServerError, "not-json"))
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.BadRequest, string.Empty));

        using var client = RedfishClientFactory.Create(
            new RedfishConnectionOptions { BaseUri = Origin },
            handler);

        var first = await Assert.ThrowsAsync<RedfishException>(
            () => client.DiscoverAsync(TestContext.Current.CancellationToken));
        Assert.Equal(500, first.StatusCode);

        var second = await Assert.ThrowsAsync<RedfishException>(
            () => client.DiscoverAsync(TestContext.Current.CancellationToken));
        Assert.Equal(400, second.StatusCode);
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new HttpRequestException("boom");
    }
}

public sealed class SessionUriFallbackTests
{
    private static readonly Uri Origin = new("https://bmc.example.test/");

    [Fact]
    public async Task Absolute_location_is_accepted()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(_ =>
            {
                var response = CreatedWithToken("token-abc", """{ "Id": "S1" }""");
                response.Headers.Location = new Uri(
                    "https://bmc.example.test/redfish/v1/SessionService/Sessions/S1",
                    UriKind.Absolute);
                return response;
            })
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.OK, Fixture("service-root.json")))
            .Enqueue(_ => new HttpResponseMessage(HttpStatusCode.NoContent));

        using var client = RedfishClientFactory.Create(Options(), handler);
        var session = await client.ConnectAsync(
            new NetworkCredential("admin", "secret"),
            TestContext.Current.CancellationToken);

        Assert.Equal("https://bmc.example.test/redfish/v1/SessionService/Sessions/S1", session.SessionUri!.AbsoluteUri);
        await session.DisposeAsync();
    }

    [Theory]
    [InlineData("""{ "@odata.id": "/redfish/v1/SessionService/Sessions/S2" }""", "S2")]
    [InlineData("""{ "Id": "S3" }""", "S3")]
    public async Task Location_falls_back_to_body(string body, string expectedId)
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(_ => CreatedWithToken("token-abc", body))
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.OK, Fixture("service-root.json")))
            .Enqueue(_ => new HttpResponseMessage(HttpStatusCode.NoContent));

        using var client = RedfishClientFactory.Create(Options(), handler);
        var session = await client.ConnectAsync(
            new NetworkCredential("admin", "secret"),
            TestContext.Current.CancellationToken);

        Assert.EndsWith("/" + expectedId, session.SessionUri!.AbsoluteUri, StringComparison.Ordinal);
        await session.DisposeAsync();
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("not-json")]
    [InlineData("")]
    public async Task Unusable_bodies_are_rejected(string body)
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(_ => CreatedWithToken("token-abc", body));

        using var client = RedfishClientFactory.Create(Options(), handler);
        await Assert.ThrowsAsync<RedfishProtocolException>(
            () => client.ConnectAsync(
                new NetworkCredential("admin", "secret"),
                TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Cross_origin_session_uri_is_rejected()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(_ =>
            {
                var response = CreatedWithToken("token-abc", "{}");
                response.Headers.Location = new Uri("https://evil.example/session/S1", UriKind.Absolute);
                return response;
            });

        using var client = RedfishClientFactory.Create(Options(), handler);
        var exception = await Assert.ThrowsAsync<RedfishProtocolException>(
            () => client.ConnectAsync(
                new NetworkCredential("admin", "secret"),
                TestContext.Current.CancellationToken));

        Assert.Contains("cross-origin", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cleanup_failure_does_not_mask_the_original_error()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(_ =>
            {
                var response = CreatedWithToken("token-abc", "{}");
                response.Headers.Location = new Uri("/redfish/v1/SessionService/Sessions/S1", UriKind.Relative);
                return response;
            })
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.InternalServerError, "{}"))
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.InternalServerError, "{}"));

        using var client = RedfishClientFactory.Create(Options(), handler);
        var exception = await Assert.ThrowsAsync<RedfishException>(
            () => client.ConnectAsync(
                new NetworkCredential("admin", "secret"),
                TestContext.Current.CancellationToken));

        Assert.Equal(500, exception.StatusCode);
        Assert.Equal(3, handler.Requests.Count);
    }

    private static HttpResponseMessage CreatedWithToken(string token, string body)
    {
        var response = StubHttpMessageHandler.Json(HttpStatusCode.Created, body);
        response.Headers.TryAddWithoutValidation("X-Auth-Token", token);
        return response;
    }

    private static RedfishConnectionOptions Options() => new()
    {
        BaseUri = Origin,
        Timeout = TimeSpan.FromSeconds(5),
    };

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(TestPaths.FixturesDirectory, name));
}

public sealed class EdgeContractTests
{
    private static readonly Uri Origin = new("https://bmc.example.test/");

    [Fact]
    public void Service_description_rejects_nulls()
    {
        var root = new ServiceRoot();
        var serviceRootUri = new Uri("https://bmc.example.test/redfish/v1");

        Assert.Throws<ArgumentNullException>(() => new RedfishServiceDescription(null!, serviceRootUri, root));
        Assert.Throws<ArgumentNullException>(() => new RedfishServiceDescription(Origin, null!, root));
        Assert.Throws<ArgumentNullException>(() => new RedfishServiceDescription(Origin, serviceRootUri, null!));
    }

    [Fact]
    public void Uri_helpers_reject_empty_and_relative_values()
    {
        Assert.Null(RedfishUri.TryResolve(Origin, null));
        Assert.Null(RedfishUri.TryResolve(Origin, " "));
        Assert.Null(RedfishUri.TryResolve(Origin, "http://[not-a-host"));
        Assert.False(RedfishUri.IsSameOrigin(new Uri("/relative", UriKind.Relative), Origin));
    }

    [Fact]
    public void Nested_cross_origin_links_are_quarantined()
    {
        using var document = JsonDocument.Parse(
            """{ "Links": { "Sessions": { "@odata.id": "https://evil.example/redfish/v1/SessionService/Sessions" } } }""");

        var root = ServiceRootMapper.Map(document.RootElement, Origin);

        Assert.Null(root.Sessions);
        Assert.Equal(
            "https://evil.example/redfish/v1/SessionService/Sessions",
            root.ExternalServiceLinks["Links.Sessions"].AbsoluteUri);
    }
}
