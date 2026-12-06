using System.Net;
using System.Text.Json;
using OpenRedfish.Core.Discovery;
using OpenRedfish.Core.Errors;
using OpenRedfish.Core.Internal;
using OpenRedfish.Core.Tests.Support;
using Xunit;

namespace OpenRedfish.Core.Tests;

public sealed class RedfishUriTests
{
    [Fact]
    public void Origin_is_normalized_with_a_trailing_slash()
    {
        Assert.Equal("https://bmc.example.test/", RedfishUri.NormalizeOrigin(new Uri("https://bmc.example.test")).AbsoluteUri);
        Assert.Equal("https://bmc.example.test/", RedfishUri.NormalizeOrigin(new Uri("https://bmc.example.test/")).AbsoluteUri);
        Assert.Equal("https://bmc.example.test/", RedfishUri.NormalizeOrigin(new Uri("https://bmc.example.test:443/")).AbsoluteUri);
    }

    [Theory]
    [InlineData("https://bmc.example.test/redfish/v1")]
    [InlineData("ftp://bmc.example.test/")]
    [InlineData("https://user:pass@bmc.example.test/")]
    [InlineData("https://bmc.example.test/?x=1")]
    [InlineData("relative/path")]
    public void Invalid_origins_are_rejected(string value)
    {
        Assert.Throws<ArgumentException>(() => RedfishUri.NormalizeOrigin(new Uri(value, UriKind.RelativeOrAbsolute)));
    }

    [Fact]
    public void Service_root_uri_is_absolute()
    {
        Assert.Equal(
            "https://bmc.example.test/redfish/v1",
            RedfishUri.ServiceRootUri(new Uri("https://bmc.example.test/")).AbsoluteUri);
    }

    [Fact]
    public void Links_resolve_relative_and_absolute()
    {
        var origin = new Uri("https://bmc.example.test/");
        Assert.Equal(
            "https://bmc.example.test/redfish/v1/Systems",
            RedfishUri.TryResolve(origin, "/redfish/v1/Systems")!.AbsoluteUri);
        Assert.Equal(
            "https://other.example.test/redfish/v1/Systems",
            RedfishUri.TryResolve(origin, "https://other.example.test/redfish/v1/Systems")!.AbsoluteUri);
        Assert.Null(RedfishUri.TryResolve(origin, "ftp://other.example.test/x"));
        Assert.Null(RedfishUri.TryResolve(origin, "/redfish/v1/Systems#fragment"));
    }

    [Fact]
    public void Same_origin_compares_scheme_host_and_port()
    {
        Assert.True(RedfishUri.IsSameOrigin(
            new Uri("https://bmc.example.test/"),
            new Uri("https://bmc.example.test:443/redfish/v1")));
        Assert.False(RedfishUri.IsSameOrigin(
            new Uri("https://bmc.example.test/"),
            new Uri("https://other.example.test/")));
        Assert.False(RedfishUri.IsSameOrigin(
            new Uri("https://bmc.example.test/"),
            new Uri("http://bmc.example.test/")));
    }
}

public sealed class ServiceRootMapperTests
{
    private static readonly Uri Origin = new("https://bmc.example.test/");

    [Fact]
    public void Fixture_maps_capabilities_links_and_oem()
    {
        using var document = JsonDocument.Parse(Fixture("service-root.json"));
        var root = ServiceRootMapper.Map(document.RootElement, Origin);

        Assert.Equal("RootService", root.Id);
        Assert.Equal("1.22.0", root.RedfishVersion);
        Assert.Equal(new Version(1, 22, 0), root.ProtocolVersion);
        Assert.Equal("Contoso", root.Vendor);

        Assert.True(root.Capabilities.IsAdvertised);
        Assert.True(root.Capabilities.SelectQuery);
        Assert.False(root.Capabilities.ExcerptQuery);
        Assert.Equal(3, root.Capabilities.ExpandMaxLevels);
        Assert.True(root.Capabilities.DeepPost);
        Assert.False(root.Capabilities.DeepPatch);
        Assert.Null(root.Capabilities.Alias);

        Assert.Equal("https://bmc.example.test/redfish/v1/Systems", root.Systems!.AbsoluteUri);
        Assert.Equal("https://bmc.example.test/redfish/v1/Registries", root.ServiceLinks["Registries"].AbsoluteUri);
        Assert.Equal("https://bmc.example.test/redfish/v1/SessionService/Sessions", root.Sessions!.AbsoluteUri);
        Assert.Equal("https://bmc.example.test/redfish/v1/Managers/BMC", root.ManagerProvidingService!.AbsoluteUri);
        Assert.Null(root.Storage);
        Assert.Empty(root.ExternalServiceLinks);

        Assert.True(root.HasOem);
        Assert.Equal("Lab", root.Oem.GetProperty("Contoso").GetProperty("FirmwareMode").GetString());
        Assert.True(root.RawJson.TryGetProperty("Registries", out _));
    }

    [Fact]
    public void Minimal_root_is_tolerated()
    {
        using var document = JsonDocument.Parse(Fixture("service-root-minimal.json"));
        var root = ServiceRootMapper.Map(document.RootElement, Origin);

        Assert.Equal("RootService", root.Id);
        Assert.False(root.Capabilities.IsAdvertised);
        Assert.Null(root.Capabilities.SelectQuery);
        Assert.Empty(root.ServiceLinks);
        Assert.Null(root.Systems);
        Assert.False(root.HasOem);
    }

    [Fact]
    public void Cross_origin_links_are_quarantined()
    {
        using var document = JsonDocument.Parse(
            """{ "Systems": { "@odata.id": "https://evil.example/redfish/v1/Systems" }, "Chassis": { "@odata.id": "/redfish/v1/Chassis" } }""");

        var root = ServiceRootMapper.Map(document.RootElement, Origin);

        Assert.Null(root.Systems);
        Assert.Equal("https://evil.example/redfish/v1/Systems", root.ExternalServiceLinks["Systems"].AbsoluteUri);
        Assert.Equal("https://bmc.example.test/redfish/v1/Chassis", root.Chassis!.AbsoluteUri);
    }

    [Fact]
    public void Malformed_capability_types_are_ignored()
    {
        using var document = JsonDocument.Parse(
            """{ "ProtocolFeaturesSupported": { "SelectQuery": "true", "ExpandQuery": { "MaxLevels": "three" } } }""");

        var root = ServiceRootMapper.Map(document.RootElement, Origin);

        Assert.True(root.Capabilities.IsAdvertised);
        Assert.Null(root.Capabilities.SelectQuery);
        Assert.Null(root.Capabilities.ExpandMaxLevels);
    }

    [Fact]
    public void Non_object_root_is_a_protocol_error()
    {
        using var document = JsonDocument.Parse("[]");
        Assert.Throws<RedfishProtocolException>(() => ServiceRootMapper.Map(document.RootElement, Origin));
    }

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(TestPaths.FixturesDirectory, name));
}

public sealed class RedfishClientDiscoveryTests
{
    private static readonly Uri Origin = new("https://bmc.example.test/");

    [Fact]
    public async Task Anonymous_discovery_maps_the_root()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.OK, Fixture("service-root.json")));

        using var client = RedfishClientFactory.Create(Options(), handler);
        var service = await client.DiscoverAsync(TestContext.Current.CancellationToken);

        Assert.Equal("https://bmc.example.test/redfish/v1", service.ServiceRootUri.AbsoluteUri);
        Assert.True(service.Capabilities.SelectQuery);
        Assert.Equal("https://bmc.example.test/redfish/v1/Systems", service.Link("Systems")!.AbsoluteUri);
        Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
        Assert.False(handler.Requests[0].Headers.ContainsKey("X-Auth-Token"));
    }

    [Fact]
    public async Task Discovery_is_cached_per_client()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.OK, Fixture("service-root.json")));

        using var client = RedfishClientFactory.Create(Options(), handler);
        var first = await client.DiscoverAsync(TestContext.Current.CancellationToken);
        var second = await client.DiscoverAsync(TestContext.Current.CancellationToken);

        Assert.Same(first, second);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Unauthorized_maps_to_authentication_exception()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(StubHttpMessageHandler.Json(
                HttpStatusCode.Unauthorized,
                """{ "error": { "code": "Base.1.0.NoValidSession", "@Message.ExtendedInfo": [ { "MessageId": "Base.1.0.NoValidSession", "Message": "No session." } ] } }"""));

        using var client = RedfishClientFactory.Create(Options(), handler);
        var exception = await Assert.ThrowsAsync<RedfishAuthenticationException>(
            () => client.DiscoverAsync(TestContext.Current.CancellationToken));

        Assert.Equal(401, exception.StatusCode);
        Assert.Equal("Base.1.0.NoValidSession", exception.MessageId);
    }

    [Fact]
    public async Task Server_error_is_transient()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.ServiceUnavailable, "{}"));

        using var client = RedfishClientFactory.Create(Options(), handler);
        var exception = await Assert.ThrowsAsync<RedfishException>(
            () => client.DiscoverAsync(TestContext.Current.CancellationToken));

        Assert.True(exception.IsTransient);
        Assert.Equal(503, exception.StatusCode);
    }

    [Fact]
    public async Task Malformed_json_is_a_protocol_error()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.OK, "not-json"));

        using var client = RedfishClientFactory.Create(Options(), handler);
        await Assert.ThrowsAsync<RedfishProtocolException>(
            () => client.DiscoverAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Invalid_options_are_rejected()
    {
        var factory = new RedfishClientFactory();

        Assert.Throws<ArgumentException>(() => factory.Create(new RedfishConnectionOptions
        {
            BaseUri = new Uri("https://bmc.example.test/redfish/v1"),
        }));

        Assert.Throws<ArgumentOutOfRangeException>(() => factory.Create(new RedfishConnectionOptions
        {
            BaseUri = Origin,
            MaxJsonDepth = 4,
        }));
    }

    private static RedfishConnectionOptions Options() => new()
    {
        BaseUri = Origin,
        Timeout = TimeSpan.FromSeconds(5),
    };

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(TestPaths.FixturesDirectory, name));
}

public sealed class SessionAuthHandlerTests
{
    [Fact]
    public async Task Token_is_attached_same_origin_but_not_cross_origin_or_session_creation()
    {
        var handler = new StubHttpMessageHandler()
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.OK, "{}"))
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.OK, "{}"))
            .Enqueue(StubHttpMessageHandler.Json(HttpStatusCode.OK, "{}"));

        var auth = new SessionAuthHandler(new Uri("https://bmc.example.test/"), handler);
        auth.SetToken("token-123");
        using var invoker = new HttpMessageInvoker(auth);
        var token = TestContext.Current.CancellationToken;

        using (var sameOrigin = new HttpRequestMessage(HttpMethod.Get, "https://bmc.example.test/redfish/v1/Systems"))
        using (await invoker.SendAsync(sameOrigin, token))
        {
        }

        using (var crossOrigin = new HttpRequestMessage(HttpMethod.Get, "https://evil.example/redfish/v1/Systems"))
        using (await invoker.SendAsync(crossOrigin, token))
        {
        }

        using (var create = new HttpRequestMessage(HttpMethod.Post, "https://bmc.example.test/redfish/v1/SessionService/Sessions"))
        using (await invoker.SendAsync(create, token))
        {
        }

        Assert.Equal("token-123", handler.Requests[0].Headers["X-Auth-Token"]);
        Assert.False(handler.Requests[1].Headers.ContainsKey("X-Auth-Token"));
        Assert.False(handler.Requests[2].Headers.ContainsKey("X-Auth-Token"));
    }
}
