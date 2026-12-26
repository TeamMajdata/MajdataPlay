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

        /// <summary>The number of account requests received by the simulated server.</summary>
        private int _requests;

        /// <summary>Gets the number of account requests started so far.</summary>
        public int Requests => Volatile.Read(ref _requests);

        /// <summary>Rejects the pending account request.</summary>
        public void Reject()
        {
            _reject.TrySetResult(true);
        }

        /// <summary>Waits for the test to finish checking the in-progress login.</summary>
        /// <param name="request">The request sent by the login scene.</param>
        /// <param name="cancellationToken">Cancels the wait when the scene closes.</param>
        /// <returns>An unauthorized response for a rejected sign-in.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            using var registration = cancellationToken.Register(() => _reject.TrySetCanceled());
            await _reject.Task.ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{}") };
        }
    }
}
