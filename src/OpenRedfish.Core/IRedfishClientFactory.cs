namespace OpenRedfish.Core;

/// <summary>
/// Creates isolated clients for destination services. Register this interface in a
/// dependency-injection container; one client per host keeps 1,000+ host fan-out
/// safe for the future WAC vMode extension.
/// </summary>
public interface IRedfishClientFactory
{
    IRedfishClient Create(RedfishConnectionOptions options);
}
