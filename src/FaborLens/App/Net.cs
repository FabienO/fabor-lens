using System;
using System.Net;
using System.Net.Http;

namespace FaborLens;

internal static class Net
{
    /// <summary>No reply from a reader or translator should be anywhere near this large.</summary>
    private const long MaxResponseBytes = 16 * 1024 * 1024;

    /// <summary>
    /// One place for the HTTP settings every service shares. Certificates are checked by Windows
    /// as normal. Redirects are off unless asked for, so a request that carries an API key in a
    /// header can never be forwarded to a different host.
    /// </summary>
    public static HttpClient CreateClient(TimeSpan timeout, bool followRedirects = false, string? userAgent = null, bool http2 = true)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            // Drop idle connections before the server does, so a request never starts on a dead one.
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = followRedirects
        };
        var client = new HttpClient(handler)
        {
            Timeout = timeout,
            MaxResponseContentBufferSize = MaxResponseBytes,
            DefaultRequestVersion = http2 ? HttpVersion.Version20 : HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent ?? "FaborLens/" + AppInfo.Version);
        return client;
    }
}
