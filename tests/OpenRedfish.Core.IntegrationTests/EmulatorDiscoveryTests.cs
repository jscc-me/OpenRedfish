using OpenRedfish.Core;
using Xunit;

namespace OpenRedfish.Core.IntegrationTests;

public sealed class EmulatorDiscoveryTests
{
    [Fact]
    public async Task Root_is_discovered_and_advertised_links_resolve()
    {
        var emulator = TestEnvironment.Emulator;

        using var client = new RedfishClientFactory().Create(new RedfishConnectionOptions
        {
            BaseUri = emulator,
            Timeout = TimeSpan.FromSeconds(20),
        });

        var service = await client.DiscoverAsync(TestContext.Current.CancellationToken);

        Assert.False(service.Capabilities.IsAdvertised);
        Assert.False(string.IsNullOrWhiteSpace(service.Root.RedfishVersion));
        Assert.NotNull(service.Link("Systems"));
        Assert.NotNull(service.Link("Registries"));
        Assert.StartsWith(
            emulator.AbsoluteUri.TrimEnd('/'),
            service.Link("Systems")!.AbsoluteUri,
            StringComparison.OrdinalIgnoreCase);
    }
}
