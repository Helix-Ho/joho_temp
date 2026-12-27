using System.Net;
using System.Net.Http;

namespace Joho.Site;

internal static class HttpsTransport
{
    internal static HttpClientHandler CreateHandler(DecompressionMethods decompression = DecompressionMethods.None)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = decompression
        };
        return handler;
    }
}
