using System.Reflection;
using Xunit;

namespace OpenRedfish.Core.Tests;

public sealed class AssemblyLoadTests
{
    [Fact]
    public void Core_assembly_loads_under_the_test_runtime()
    {
        var assembly = Assembly.Load("OpenRedfish.Core");

        Assert.Equal("OpenRedfish.Core", assembly.GetName().Name);
    }

    [Fact]
    public void Sanitized_fixtures_are_present()
    {
        var fixture = Path.Combine(TestPaths.FixturesDirectory, "service-root.json");

        Assert.True(File.Exists(fixture), $"Missing fixture: {fixture}");

        var json = File.ReadAllText(fixture);
        Assert.Contains("\"Oem\"", json, StringComparison.Ordinal);
    }
}
