using Xunit;

namespace OpenRedfish.Core.IntegrationTests;

internal static class TestEnvironment
{
    public static Uri Emulator => Require("OPENREDFISH_EMULATOR_URI");

    public static Uri Facade => Require("OPENREDFISH_FACADE_URI");

    private static Uri Require(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        Assert.SkipUnless(
            !string.IsNullOrWhiteSpace(value) && Uri.TryCreate(value, UriKind.Absolute, out _),
            $"{name} is not set; Tier 2 scenarios only run under build/Invoke-Tier2.ps1 or CI.");

        return new Uri(value!, UriKind.Absolute);
    }
}
