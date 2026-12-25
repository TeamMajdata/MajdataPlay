using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Net.Curl
{
    /// <summary>Applies the cookie store of one logical session to a shared libcurl transport.</summary>
    internal sealed class CurlSessionHandler : HttpMessageHandler
    {
        /// <summary>The transport that owns the worker and connection pool.</summary>
        private readonly CurlHttpMessageHandler _transport;

        /// <summary>The session's cookie store, or null for public downloads.</summary>
        private readonly CookieContainer? _cookies;

        /// <summary>Creates a session without transferring ownership of the underlying transport.</summary>
        /// <param name="transport">The shared transport.</param>
        /// <param name="cookies">The cookie store for this session.</param>
        public CurlSessionHandler(CurlHttpMessageHandler transport, CookieContainer? cookies)
        {
            _transport = transport;
            _cookies = cookies;
        }

        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return _transport.SendSessionAsync(request, _cookies, cancellationToken);
        }
    }
}
