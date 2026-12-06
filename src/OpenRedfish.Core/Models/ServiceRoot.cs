using System.Text.Json;

namespace OpenRedfish.Core.Models;

/// <summary>
/// Typed projection of <c>/redfish/v1</c>. Every scalar is optional: a destination
/// that omits a property is reported as null rather than rejected. <see cref="RawJson"/>
/// and <see cref="Oem"/> preserve the document exactly.
/// </summary>
public sealed class ServiceRoot
{
    public string? Id { get; init; }
    public string? Name { get; init; }
    public string? RedfishVersion { get; init; }
    public Version? ProtocolVersion { get; init; }
    public string? Uuid { get; init; }
    public string? Vendor { get; init; }
    public string? Product { get; init; }

    public RedfishServiceCapabilities Capabilities { get; init; } = new();

    /// <summary>Every same-origin top-level service link, keyed by its JSON property name.</summary>
    public IReadOnlyDictionary<string, Uri> ServiceLinks { get; init; } = new Dictionary<string, Uri>(StringComparer.Ordinal);

    /// <summary>Cross-origin links, preserved for visibility but never followed with the session token.</summary>
    public IReadOnlyDictionary<string, Uri> ExternalServiceLinks { get; init; } = new Dictionary<string, Uri>(StringComparer.Ordinal);

    public Uri? Systems { get; init; }
    public Uri? Chassis { get; init; }
    public Uri? Managers { get; init; }
    public Uri? Storage { get; init; }
    public Uri? SessionService { get; init; }
    public Uri? Tasks { get; init; }
    public Uri? Sessions { get; init; }
    public Uri? ManagerProvidingService { get; init; }

    /// <summary>The raw <c>Oem</c> element, or <see cref="JsonValueKind.Undefined"/> when absent.</summary>
    public JsonElement Oem { get; init; }

    /// <summary>A detached clone of the whole service-root document.</summary>
    public JsonElement RawJson { get; init; }

    public bool HasOem => Oem.ValueKind != JsonValueKind.Undefined;
}
