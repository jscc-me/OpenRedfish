using System.Text.Json;

namespace OpenRedfish.Core.Errors;

/// <summary>Extracts the Redfish MessageId and message from an error response body.</summary>
internal static class RedfishError
{
    public static (string? MessageId, string? Message) Parse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (null, null);
        }

        try
        {
            using var document = JsonDocument.Parse(body, new JsonDocumentOptions
            {
                MaxDepth = 32,
                AllowTrailingCommas = true,
            });

            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("error", out var error) ||
                error.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            string? messageId = null;
            string? message = null;

            if (error.TryGetProperty("@Message.ExtendedInfo", out var info) &&
                info.ValueKind == JsonValueKind.Array &&
                info.GetArrayLength() > 0)
            {
                var first = info[0];
                if (first.ValueKind == JsonValueKind.Object)
                {
                    messageId = GetString(first, "MessageId");
                    message = GetString(first, "Message");
                }
            }

            message ??= GetString(error, "message");
            messageId ??= GetString(error, "code");

            return (messageId, message);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static string? GetString(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
