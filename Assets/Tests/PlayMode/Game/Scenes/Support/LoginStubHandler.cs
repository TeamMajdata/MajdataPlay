using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Tests.Game.Scenes.PlayMode.Support
{
    /// <summary>Holds an account request open so the login form can be inspected before rejection.</summary>
    internal sealed class LoginStubHandler : HttpMessageHandler
    {
        /// <summary>Signals when the test is ready to reject the account request.</summary>
        private readonly TaskCompletionSource<bool> _reject = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The number of QR authorization checks received.</summary>
        private int _polls;

        /// <summary>Gets the number of QR authorization checks so far.</summary>
        public int Polls => Volatile.Read(ref _polls);

        /// <summary>The number of account requests received by the simulated server.</summary>
        private int _accountRequests;

        /// <summary>Gets the number of account requests started so far.</summary>
        public int AccountRequests => Volatile.Read(ref _accountRequests);

        /// <summary>Rejects the pending account request.</summary>
        public void Reject()
        {
            _reject.TrySetResult(true);
        }

        /// <summary>Grants the second QR poll and holds the password or profile request until rejection.</summary>
        /// <param name="request">The request sent by the login scene.</param>
        /// <param name="cancellationToken">Cancels the wait when the scene closes.</param>
        /// <returns>The simulated QR response or an unauthorized account response.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/machine/auth/request")
            {
                var response = new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent("{\"requestId\":\"test\"}")
                };
                response.Headers.Location = new Uri("https://login.invalid/approve");
                return response;
            }
            if (path.StartsWith("/api/machine/auth/", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref _polls) == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent(string.Empty) };
                }
                const string GrantJson = "{\"token\":\"00112233-4444-5555-6666-777788889999\",\"userInfo\":{\"username\":\"player\"}}";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(GrantJson) };
            }

            Interlocked.Increment(ref _accountRequests);
            using var registration = cancellationToken.Register(() => _reject.TrySetCanceled());
            await _reject.Task.ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{}") };
        }
    }
}
