using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using OpenRedfish.Core;
using Xunit;

namespace OpenRedfish.Core.IntegrationTests;

[CollectionDefinition("facade", DisableParallelization = true)]
public sealed class FacadeCollectionDefinition
{
}

[Collection("facade")]
public sealed class FacadeSessionTests
{
    [Fact]
    public async Task Connect_and_dispose_leaves_no_session()
    {
        var facade = TestEnvironment.Facade;
        using var http = CreateHttpClient(facade);
        var cancellationToken = TestContext.Current.CancellationToken;

        var observer = await CreateRawSessionAsync(http, cancellationToken);
        try
        {
            string targetId;
            using (var client = new RedfishClientFactory().Create(Options(facade)))
            {
                var session = await client.ConnectAsync(
                    new NetworkCredential("admin", "secret"),
                    cancellationToken);

                Assert.NotNull(session.SessionUri);
                targetId = session.SessionUri!.Segments.Last().TrimEnd('/');
                await session.DisposeAsync();
            }

            var remaining = await ListSessionIdsAsync(http, observer.Token, cancellationToken);
            Assert.DoesNotContain(remaining, id => id.EndsWith("/" + targetId, StringComparison.Ordinal));
        }
        finally
        {
            await DeleteRawSessionAsync(http, observer, cancellationToken);
        }
    }

    [Fact]
    public async Task Facade_rewrites_emulator_links_and_hosts_a_session()
    {
        var facade = TestEnvironment.Facade;

        using var client = new RedfishClientFactory().Create(Options(facade));
        var session = await client.ConnectAsync(
            new NetworkCredential("admin", "secret"),
            TestContext.Current.CancellationToken);

        Assert.NotNull(session.SessionUri);
        Assert.NotNull(session.Service.Link("Systems"));
        Assert.NotNull(session.Service.Link("Tasks"));
        Assert.Null(session.Service.Link("TaskService"));

        await session.DisposeAsync();
        Assert.True(session.IsDisposed);
        Assert.Null(session.DisposalError);
    }

    [Fact]
    public async Task Anonymous_root_discovery_works_through_the_facade()
    {
        var facade = TestEnvironment.Facade;

        using var client = new RedfishClientFactory().Create(Options(facade));
        var service = await client.DiscoverAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(service.Link("Systems"));
        Assert.False(service.Capabilities.IsAdvertised);
    }

    [Fact]
    public async Task Protected_resources_require_a_valid_token()
    {
        var facade = TestEnvironment.Facade;
        using var http = CreateHttpClient(facade);
        var cancellationToken = TestContext.Current.CancellationToken;

        using (var anonymous = await http.GetAsync(new Uri(facade, "/redfish/v1/Systems"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        using (var request = new HttpRequestMessage(HttpMethod.Get, new Uri(facade, "/redfish/v1/Systems")))
        {
            request.Headers.TryAddWithoutValidation("X-Auth-Token", "not-a-real-token");
            using var invalid = await http.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        }
    }

    private static RedfishConnectionOptions Options(Uri facade) => new()
    {
        BaseUri = facade,
        Timeout = TimeSpan.FromSeconds(20),
    };

    private static HttpClient CreateHttpClient(Uri facade) => new()
    {
        BaseAddress = facade,
        Timeout = TimeSpan.FromSeconds(20),
    };

    private static async Task<(string Token, string Id)> CreateRawSessionAsync(
        HttpClient http,
        CancellationToken cancellationToken)
    {
        var content = new StringContent(
            JsonSerializer.Serialize(new { UserName = "observer", Password = "observer-pass" }),
            Encoding.UTF8,
            "application/json");

        using var response = await http.PostAsync(
            new Uri(http.BaseAddress!, "/redfish/v1/SessionService/Sessions"),
            content,
            cancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var token = response.Headers.GetValues("X-Auth-Token").Single();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var id = document.RootElement.GetProperty("Id").GetString()!;

        return (token, id);
    }

    private static async Task DeleteRawSessionAsync(
        HttpClient http,
        (string Token, string Id) session,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            new Uri(http.BaseAddress!, $"/redfish/v1/SessionService/Sessions/{session.Id}"));

        request.Headers.TryAddWithoutValidation("X-Auth-Token", session.Token);
        using var response = await http.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<List<string>> ListSessionIdsAsync(
        HttpClient http,
        string token,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri(http.BaseAddress!, "/redfish/v1/SessionService/Sessions"));

        request.Headers.TryAddWithoutValidation("X-Auth-Token", token);
        using var response = await http.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return document.RootElement
            .GetProperty("Members")
            .EnumerateArray()
            .Select(member => member.GetProperty("@odata.id").GetString()!)
            .ToList();
    }
}
