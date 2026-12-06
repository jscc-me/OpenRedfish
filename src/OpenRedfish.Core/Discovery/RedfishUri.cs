using OpenRedfish.Core.Errors;

namespace OpenRedfish.Core.Discovery;

/// <summary>
/// URI rules for Redfish service roots and <c>@odata.id</c> values. Normalization
/// is deliberate: a trailing slash is equivalent, relative links resolve against
/// the service origin, and non-HTTP schemes are rejected.
/// </summary>
public static class RedfishUri
{
    public static Uri NormalizeOrigin(Uri baseUri)
    {
        ArgumentNullException.ThrowIfNull(baseUri);

        if (!baseUri.IsAbsoluteUri)
        {
            throw new ArgumentException("The Redfish base URI must be absolute.", nameof(baseUri));
        }

        if (baseUri.Scheme != Uri.UriSchemeHttps && baseUri.Scheme != Uri.UriSchemeHttp)
        {
            throw new ArgumentException("The Redfish base URI must use http or https.", nameof(baseUri));
        }

        if (!string.IsNullOrEmpty(baseUri.UserInfo))
        {
            throw new ArgumentException("The Redfish base URI must not contain user information.", nameof(baseUri));
        }

        if (!string.IsNullOrEmpty(baseUri.Query) || !string.IsNullOrEmpty(baseUri.Fragment))
        {
            throw new ArgumentException("The Redfish base URI must not contain a query or fragment.", nameof(baseUri));
        }

        if (baseUri.AbsolutePath is not ("/" or ""))
        {
            throw new ArgumentException(
                "The Redfish base URI must be the service origin; path prefixes are not supported.",
                nameof(baseUri));
        }

        var builder = new UriBuilder(baseUri.Scheme, baseUri.Host, baseUri.Port)
        {
            Path = "/",
            Query = string.Empty,
            Fragment = string.Empty,
        };

        return builder.Uri;
    }

    public static Uri ServiceRootUri(Uri baseUri) => new(baseUri, "/redfish/v1");

    /// <summary>Resolve an <c>@odata.id</c> value; returns null when it is not a usable HTTP(S) URI.</summary>
    public static Uri? TryResolve(Uri baseUri, string? odataId)
    {
        if (string.IsNullOrWhiteSpace(odataId))
        {
            return null;
        }

        if (!Uri.TryCreate(baseUri, odataId, out var resolved) || !resolved.IsAbsoluteUri)
        {
            return null;
        }

        if (resolved.Scheme != Uri.UriSchemeHttps && resolved.Scheme != Uri.UriSchemeHttp)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(resolved.UserInfo) || !string.IsNullOrEmpty(resolved.Fragment))
        {
            return null;
        }

        return resolved;
    }

    public static bool IsSameOrigin(Uri left, Uri right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        if (!left.IsAbsoluteUri || !right.IsAbsoluteUri)
        {
            return false;
        }

        return Uri.Compare(
                   left,
                   right,
                   UriComponents.SchemeAndServer,
                   UriFormat.SafeUnescaped,
                   StringComparison.OrdinalIgnoreCase) == 0;
    }
}
