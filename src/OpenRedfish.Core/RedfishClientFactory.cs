using System.Net.Http;
using OpenRedfish.Core.Discovery;

namespace OpenRedfish.Core;

/// <summary>Validates options and creates an isolated client per destination.</summary>
public sealed class RedfishClientFactory : IRedfishClientFactory
{
#pragma warning disable CA1822 // the interface contract keeps the factory injectable and stateless
    public IRedfishClient Create(RedfishConnectionOptions options)
#pragma warning restore CA1822
    {
        ArgumentNullException.ThrowIfNull(options);
        return new RedfishClient(Normalize(options));
    }

    internal static IRedfishClient Create(RedfishConnectionOptions options, HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(handler);
        return new RedfishClient(Normalize(options), handler);
    }

    private static RedfishConnectionOptions Normalize(RedfishConnectionOptions options)
    {
        var origin = RedfishUri.NormalizeOrigin(options.BaseUri);

        if (options.Timeout <= TimeSpan.Zero || options.Timeout > TimeSpan.FromMinutes(10))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.Timeout,
                "Timeout must be greater than zero and at most 10 minutes.");
        }

        if (options.MaxJsonDepth < 16)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.MaxJsonDepth,
                "MaxJsonDepth must be at least 16; OpenRedfish never truncates responses by default.");
        }

        if (string.IsNullOrWhiteSpace(options.UserAgent))
        {
            throw new ArgumentException("UserAgent must not be empty.", nameof(options));
        }

        return new RedfishConnectionOptions
        {
            BaseUri = origin,
            SkipCertificateCheck = options.SkipCertificateCheck,
            Timeout = options.Timeout,
            UserAgent = options.UserAgent,
            MaxJsonDepth = options.MaxJsonDepth,
        };
    }
}
