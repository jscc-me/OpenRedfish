using System.Net;
using System.Net.Http;

namespace OpenRedfish.Core.Internal;

internal static class RedfishHttpHandlerFactory
{
    public static SocketsHttpHandler Create(RedfishConnectionOptions options)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(10),
        };

        if (options.SkipCertificateCheck)
        {
            // Scoped to this client's handler. There is deliberately no static or
            // process-wide switch; callers opt in per destination.
#pragma warning disable CA5359 // certificate validation is skipped by explicit per-client opt-in
            handler.SslOptions.RemoteCertificateValidationCallback = static (_, _, _, _) => true;
#pragma warning restore CA5359
        }

        return handler;
    }
}
