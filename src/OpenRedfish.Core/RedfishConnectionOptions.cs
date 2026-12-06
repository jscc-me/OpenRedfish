namespace OpenRedfish.Core;

/// <summary>
/// Immutable connection settings for one destination service. A client owns one
/// handler, one base URI and (after Connect) at most one server session.
/// </summary>
public sealed class RedfishConnectionOptions
{
    /// <summary>Service origin, for example <c>https://bmc.example.test</c>. Path, query, fragment and user info are rejected.</summary>
    public required Uri BaseUri { get; init; }

    /// <summary>Skip TLS certificate validation for this client's handler only. Never process-wide.</summary>
    public bool SkipCertificateCheck { get; init; }

    /// <summary>Per-request timeout. Defaults to 30 seconds.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>User-Agent sent with every request.</summary>
    public string UserAgent { get; init; } = "OpenRedfish/0.1";

    /// <summary>Maximum JSON nesting depth accepted from the service. Defaults to 64; never silently truncates.</summary>
    public int MaxJsonDepth { get; init; } = 64;
}
