using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace MajAudioValidation.Support
{
    /// <summary>Serves one file over HTTP on this computer.</summary>
    internal sealed class LoopbackServer : IDisposable
    {
        /// <summary>The path that is answered without a content length.</summary>
        internal const string ChunkedPath = "chunked";

        /// <summary>The HTTP server.</summary>
        private readonly HttpListener _listener = new HttpListener();

        /// <summary>The served file.</summary>
        private readonly byte[] _file;

        /// <summary>Starts to serve a file.</summary>
        /// <param name="file">The file.</param>
        internal LoopbackServer(byte[] file)
        {
            _file = file;
            Address = new Uri($"http://127.0.0.1:{FindFreePort()}/");
            _listener.Prefixes.Add(Address.ToString());
            _listener.Start();
            _ = Task.Run(ServeAsync);
        }

        /// <summary>Gets the address of the server.</summary>
        internal Uri Address { get; }

        /// <summary>Stops the server.</summary>
        public void Dispose()
        {
            _listener.Close();
        }

        /// <summary>Finds a port that nothing listens on.</summary>
        /// <returns>The port.</returns>
        private static int FindFreePort()
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            return ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        /// <summary>Answers requests until the server is stopped.</summary>
        /// <returns>The completed service.</returns>
        private async Task ServeAsync()
        {
            while (_listener.IsListening)
            {
                try
                {
                    var context = await _listener.GetContextAsync();
                    await AnswerAsync(context);
                }
                catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
                {
                    // The server was stopped, or a client closed its connection.
                }
            }
        }

        /// <summary>Sends the file in parts, so that it arrives while it is already being decoded.</summary>
        /// <param name="context">The request.</param>
        /// <returns>The completed answer.</returns>
        private async Task AnswerAsync(HttpListenerContext context)
        {
            const int PartBytes = 20000;
            using var response = context.Response;
            if (context.Request.Url!.AbsolutePath.EndsWith(ChunkedPath, StringComparison.Ordinal))
            {
                response.SendChunked = true;
            }
            else
            {
                response.ContentLength64 = _file.Length;
            }
            for (var sent = 0; sent < _file.Length; sent += PartBytes)
            {
                await response.OutputStream.WriteAsync(_file.AsMemory(sent, Math.Min(PartBytes, _file.Length - sent)));
                await Task.Delay(1);
            }
        }
    }
}
