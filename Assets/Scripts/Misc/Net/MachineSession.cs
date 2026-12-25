using Cysharp.Threading.Tasks;
using MajdataNet.Client;
using MajdataNet.Client.Models;
using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using MachineInfo = MajdataPlay.Net.Models.MachineInfo;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Maintains cabinet registration across player logins on one endpoint.</summary>
    internal sealed class MachineSession
    {
        /// <summary>The session whose cookies identify the cabinet.</summary>
        private readonly ApiEndpointContext _context;

        /// <summary>Gets whether the server confirmed this cabinet, or null before registration.</summary>
        public bool? IsRegistered { get; internal set; }

        /// <summary>Gets whether this endpoint supports cabinet registration, or null before the first attempt.</summary>
        public bool? IsSupported { get; internal set; }

        /// <summary>Associates cabinet state with the endpoint that owns its SDK client.</summary>
        /// <param name="context">The current endpoint session.</param>
        public MachineSession(ApiEndpointContext context)
        {
            _context = context;
        }

        /// <summary>Checks an existing cabinet registration without attempting to create a new one.</summary>
        /// <param name="token">Cancels the check.</param>
        /// <returns>A task completing when the registration state is refreshed.</returns>
        /// <exception cref="OperationCanceledException">The check was canceled.</exception>
        public async ValueTask RevalidateAsync(CancellationToken token)
        {
            using (await _context.LockAsync(token))
            {
                if (IsRegistered == true)
                {
                    var result = await _context.Client.Machine.GetInfoAsync(token).ConfigureAwait(false);
                    IsRegistered = result.IsSuccess;
                }
            }
        }

        /// <summary>Registers the cabinet if necessary and requests a single QR authorization.</summary>
        /// <param name="machine">The cabinet settings to send during registration.</param>
        /// <param name="token">Cancels registration and the subsequent request.</param>
        /// <returns>The authorization result, or null if registration failed or is unsupported.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the operation.</exception>
        public async Task<ApiResult<AuthorizationRequest>?> RequestAuthorizationAsync(MachineInfo machine, CancellationToken token = default)
        {
            await UniTask.SwitchToThreadPool();
            using (await _context.LockAsync(token))
            {
                if (IsSupported == false)
                {
                    return null;
                }
                if (IsRegistered != true)
                {
                    if (machine.Name is not { } name || string.IsNullOrWhiteSpace(name))
                    {
                        return null;
                    }
                    var registration = await _context.Client.Machine.RegisterAsync(name, machine.Description, token).ConfigureAwait(false);
                    IsSupported = registration.StatusCode != HttpStatusCode.NotFound;
                    IsRegistered = registration.IsSuccess;
                    if (!registration.IsSuccess)
                    {
                        return null;
                    }
                }
            }
            return await _context.Client.Machine.RequestAuthorizationAsync(token).ConfigureAwait(false);
        }
    }
}
