namespace OpenRedfish.Core.Errors;

/// <summary>Base exception for every failure raised by the Redfish client.</summary>
public class RedfishException : Exception
{
    public RedfishException(
        string message,
        int? statusCode = null,
        string? messageId = null,
        Uri? requestUri = null,
        string? responseBody = null,
        bool isTransient = false,
        Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        MessageId = messageId;
        RequestUri = requestUri;
        ResponseBody = responseBody;
        IsTransient = isTransient;
    }

    public int? StatusCode { get; }

    /// <summary>Redfish MessageId from <c>@Message.ExtendedInfo</c> when the service supplied one.</summary>
    public string? MessageId { get; }

    public Uri? RequestUri { get; }

    /// <summary>Raw response body, truncated by callers if it is large. Never contains a token.</summary>
    public string? ResponseBody { get; }

    /// <summary>True for timeouts, connection failures and 429/5xx responses.</summary>
    public bool IsTransient { get; }
}

/// <summary>The service rejected the credentials or the session token.</summary>
public sealed class RedfishAuthenticationException : RedfishException
{
    public RedfishAuthenticationException(
        string message,
        int? statusCode = null,
        string? messageId = null,
        Uri? requestUri = null,
        string? responseBody = null)
        : base(message, statusCode, messageId, requestUri, responseBody)
    {
    }
}

/// <summary>The response was not a usable Redfish document.</summary>
public sealed class RedfishProtocolException : RedfishException
{
    public RedfishProtocolException(
        string message,
        int? statusCode = null,
        string? messageId = null,
        Uri? requestUri = null,
        string? responseBody = null,
        Exception? innerException = null)
        : base(message, statusCode, messageId, requestUri, responseBody, isTransient: false, innerException)
    {
    }
}

/// <summary>Transport-level failure: DNS, TLS, connection reset or timeout.</summary>
public sealed class RedfishTransportException : RedfishException
{
    public RedfishTransportException(
        string message,
        Uri? requestUri = null,
        bool isTransient = true,
        Exception? innerException = null)
        : base(message, statusCode: null, messageId: null, requestUri, responseBody: null, isTransient, innerException)
    {
    }
}
