using OpenRedfish.Core.Models;

namespace OpenRedfish.Core.Discovery;

/// <summary>Everything discovery learned about one destination service.</summary>
public sealed class RedfishServiceDescription
{
    public RedfishServiceDescription(Uri baseUri, Uri serviceRootUri, ServiceRoot root)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        ArgumentNullException.ThrowIfNull(serviceRootUri);
        ArgumentNullException.ThrowIfNull(root);

        BaseUri = baseUri;
        ServiceRootUri = serviceRootUri;
        Root = root;
    }

    public Uri BaseUri { get; }

    public Uri ServiceRootUri { get; }

    public ServiceRoot Root { get; }

    public RedfishServiceCapabilities Capabilities => Root.Capabilities;

    public IReadOnlyDictionary<string, Uri> ServiceLinks => Root.ServiceLinks;

    public IReadOnlyDictionary<string, Uri> ExternalServiceLinks => Root.ExternalServiceLinks;

    /// <summary>Resolve a top-level service link by its JSON property name, for example "Systems".</summary>
    public Uri? Link(string serviceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        return Root.ServiceLinks.TryGetValue(serviceName, out var uri) ? uri : null;
    }
}
