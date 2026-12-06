using System.Text.Json;
using OpenRedfish.Core.Errors;
using OpenRedfish.Core.Models;

namespace OpenRedfish.Core.Discovery;

/// <summary>
/// Maps a service-root JSON document onto the typed model. The mapper is
/// deliberately tolerant: missing properties become null and malformed capability
/// values are ignored, because the raw document is always preserved and a
/// partially non-conformant BMC must not block discovery. The map is strict about
/// one security property: cross-origin links are quarantined.
/// </summary>
internal static class ServiceRootMapper
{
    public static ServiceRoot Map(JsonElement document, Uri baseUri)
    {
        if (document.ValueKind != JsonValueKind.Object)
        {
            throw new RedfishProtocolException(
                $"The service root must be a JSON object, but the response was {document.ValueKind}.");
        }

        var serviceLinks = new Dictionary<string, Uri>(StringComparer.Ordinal);
        var externalLinks = new Dictionary<string, Uri>(StringComparer.Ordinal);

        foreach (var property in document.EnumerateObject())
        {
            if (!IsServiceLinkCandidate(property.Name, property.Value))
            {
                continue;
            }

            var resolved = RedfishUri.TryResolve(baseUri, GetOdataId(property.Value));
            if (resolved is null)
            {
                continue;
            }

            if (RedfishUri.IsSameOrigin(baseUri, resolved))
            {
                serviceLinks[property.Name] = resolved;
            }
            else
            {
                externalLinks[property.Name] = resolved;
            }
        }

        var version = GetString(document, "RedfishVersion");

        var root = new ServiceRoot
        {
            Id = GetString(document, "Id"),
            Name = GetString(document, "Name"),
            RedfishVersion = version,
            ProtocolVersion = Version.TryParse(version, out var parsedVersion) ? parsedVersion : null,
            Uuid = GetString(document, "UUID"),
            Vendor = GetString(document, "Vendor"),
            Product = GetString(document, "Product"),
            Capabilities = MapCapabilities(document),
            ServiceLinks = serviceLinks,
            ExternalServiceLinks = externalLinks,
            Systems = TypedLink(serviceLinks, "Systems"),
            Chassis = TypedLink(serviceLinks, "Chassis"),
            Managers = TypedLink(serviceLinks, "Managers"),
            Storage = TypedLink(serviceLinks, "Storage"),
            SessionService = TypedLink(serviceLinks, "SessionService"),
            Tasks = TypedLink(serviceLinks, "Tasks"),
            Sessions = NestedLink(document, "Links", "Sessions", baseUri, externalLinks),
            ManagerProvidingService = NestedLink(document, "Links", "ManagerProvidingService", baseUri, externalLinks),
            Oem = CloneProperty(document, "Oem"),
            RawJson = document.Clone(),
        };

        return root;
    }

    private static RedfishServiceCapabilities MapCapabilities(JsonElement document)
    {
        if (!document.TryGetProperty("ProtocolFeaturesSupported", out var features) ||
            features.ValueKind != JsonValueKind.Object)
        {
            return new RedfishServiceCapabilities();
        }

        return new RedfishServiceCapabilities
        {
            IsAdvertised = true,
            Alias = GetBoolean(features, "Alias"),
            ClientContextQuery = GetBoolean(features, "ClientContextQuery"),
            ExcerptQuery = GetBoolean(features, "ExcerptQuery"),
            FilterQuery = GetBoolean(features, "FilterQuery"),
            FilterQueryComparisonOperations = GetBoolean(features, "FilterQueryComparisonOperations"),
            FilterQueryCompoundOperations = GetBoolean(features, "FilterQueryCompoundOperations"),
            IncludeOriginOfConditionQuery = GetBoolean(features, "IncludeOriginOfConditionQuery"),
            MultipleHttpRequests = GetBoolean(features, "MultipleHTTPRequests"),
            OnlyMemberQuery = GetBoolean(features, "OnlyMemberQuery"),
            SelectQuery = GetBoolean(features, "SelectQuery"),
            TopSkipQuery = GetBoolean(features, "TopSkipQuery"),
            ExpandAll = GetNestedBoolean(features, "ExpandQuery", "ExpandAll"),
            ExpandLevels = GetNestedBoolean(features, "ExpandQuery", "Levels"),
            ExpandLinks = GetNestedBoolean(features, "ExpandQuery", "Links"),
            ExpandMaxLevels = GetNestedInteger(features, "ExpandQuery", "MaxLevels"),
            ExpandNoLinks = GetNestedBoolean(features, "ExpandQuery", "NoLinks"),
            DeepPatch = GetNestedBoolean(features, "DeepOperations", "DeepPATCH"),
            DeepPost = GetNestedBoolean(features, "DeepOperations", "DeepPOST"),
            DeepMaxLevels = GetNestedInteger(features, "DeepOperations", "MaxLevels"),
        };
    }

    private static bool IsServiceLinkCandidate(string name, JsonElement value)
    {
        if (name.StartsWith('@') ||
            name is "Oem" or "Links" or "Actions" or "ProtocolFeaturesSupported")
        {
            return false;
        }

        return value.ValueKind == JsonValueKind.Object && GetOdataId(value) is not null;
    }

    private static string? GetOdataId(JsonElement link)
    {
        if (link.ValueKind != JsonValueKind.Object ||
            !link.TryGetProperty("@odata.id", out var id) ||
            id.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return id.GetString();
    }

    private static Uri? TypedLink(Dictionary<string, Uri> links, string name) =>
        links.TryGetValue(name, out var uri) ? uri : null;

    private static Uri? NestedLink(
        JsonElement document,
        string container,
        string name,
        Uri baseUri,
        Dictionary<string, Uri> externalLinks)
    {
        if (!document.TryGetProperty(container, out var parent) || parent.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!parent.TryGetProperty(name, out var link))
        {
            return null;
        }

        var resolved = RedfishUri.TryResolve(baseUri, GetOdataId(link));
        if (resolved is null)
        {
            return null;
        }

        if (RedfishUri.IsSameOrigin(baseUri, resolved))
        {
            return resolved;
        }

        externalLinks[$"{container}.{name}"] = resolved;
        return null;
    }

    private static string? GetString(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool? GetBoolean(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    private static bool? GetNestedBoolean(JsonElement parent, string container, string name)
    {
        if (!parent.TryGetProperty(container, out var child) || child.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return GetBoolean(child, name);
    }

    private static int? GetNestedInteger(JsonElement parent, string container, string name)
    {
        if (!parent.TryGetProperty(container, out var child) || child.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return child.TryGetProperty(name, out var value) &&
               value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt32(out var number)
            ? number
            : null;
    }

    private static JsonElement CloneProperty(JsonElement document, string name) =>
        document.TryGetProperty(name, out var value) ? value.Clone() : default;
}
