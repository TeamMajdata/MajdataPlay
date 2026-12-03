#nullable enable
using System;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Routes Unity's output between the phone and an external display with a per-route handshake. While no external
    /// display waits or owns the output, phone display scaling runs normally, even with external output switched on.
    /// When Java reports a waiting display, the renderer availability is checked again, the phone-scaler override is
    /// acquired, and only then is Java authorized to bind that display. After the display is unplugged, the output
    /// returns to the phone or output is switched off, ownership is followed until Java confirmed the detach and the
    /// phone rendering buffer matched the phone display in two samples; only then is the override released with the
    /// validated phone size. While Java reports <see cref="ExternalDisplayOwnership.Returning"/>, the override stays
    /// held, the external layout is inactive and nothing is resized. The class has no Unity dependency so that tests can
    /// run it directly.
    /// </summary>
    internal sealed class ExternalDisplaySession
    {
        /// <summary>The interval between display-session polls, in seconds.</summary>
        public const float PollInterval = .1f;
        /// <summary>
        /// The interval between renderer availability checks while only Unity's own secondary display window blocks
        /// external output, in seconds.
        /// </summary>
        public const float BusyRecheckInterval = 1f;

        /// <summary>The Java session.</summary>
        private readonly IAndroidDashboardBridge _bridge;
        /// <summary>The Unity display operations, wrapped so that a release waits while Java may still bind.</summary>
        private readonly HoldingHost _host;
        /// <summary>Returns the current unscaled time in seconds.</summary>
        private readonly Func<float> _clock;
        /// <summary>Resolves the current renderer availability, see <see cref="ExternalDisplayAvailability"/>.</summary>
        private readonly Func<int> _resolveAvailability;
        /// <summary>The backoff of the display polls.</summary>
        private readonly AndroidControllerRetry _pollRetry = new(1f, 30f);
        /// <summary>The backoff of the display configuration.</summary>
        private readonly AndroidControllerRetry _configRetry = new(1f, 30f);
        /// <summary>Follows which display owns Unity's output while the override is held, or null.</summary>
        private ExternalDisplayOwnership? _ownership;
        /// <summary>The latest requested configuration.</summary>
        private Request _request;
        /// <summary>Whether <see cref="_request"/> still has to reach Java.</summary>
        private bool _configPending;
        /// <summary>The waiting display that Java was authorized to bind and has not bound or dropped yet, or zero.</summary>
        private long _authorized;
        /// <summary>The time of the next display poll.</summary>
        private float _nextPoll;
        /// <summary>The time of the next availability check while Unity's secondary display blocks output.</summary>
        private float _nextBusyRecheck;

        /// <summary>Creates the session; nothing is acquired until Java reports a waiting external display.</summary>
        /// <param name="bridge">The Java session.</param>
        /// <param name="host">The Unity display operations.</param>
        /// <param name="clock">Returns the current unscaled time in seconds.</param>
        /// <param name="resolveAvailability">
        /// Resolves the current renderer availability before a waiting display is authorized, see
        /// <see cref="ExternalDisplayAvailability.Resolve"/>.
        /// </param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public ExternalDisplaySession(IAndroidDashboardBridge bridge, IExternalDisplayHost host, Func<float> clock,
                                      Func<int> resolveAvailability)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            _host = new HoldingHost(host ?? throw new ArgumentNullException(nameof(host)));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _resolveAvailability = resolveAvailability ?? throw new ArgumentNullException(nameof(resolveAvailability));
        }

        /// <summary>Raised when the phone buffer settled after an external route, so the phone refresh request is reapplied.</summary>
        public event Action? PhoneRestored;

        /// <summary>Gets whether an external display owns Unity's output.</summary>
        public bool ExternalActive => _ownership?.ExternalActive ?? false;

        /// <summary>Gets whether the phone-scaler override is held or still has to be released.</summary>
        public bool HoldsDisplay => _ownership is not null;

        /// <summary>Gets whether external output is requested and allowed to bind.</summary>
        public bool OutputRequested => _request.Output && _request.Availability == ExternalDisplayAvailability.Available;

        /// <summary>
        /// Requests a display configuration; Java receives it on this call or, after a failure, on its retry. Nothing is
        /// acquired or released here: the display polls of <see cref="OnPreUpdate"/> follow Java.
        /// </summary>
        /// <param name="output">Whether external output is enabled.</param>
        /// <param name="rotationDegrees">The external rotation: 90 or 270.</param>
        /// <param name="frameRate">The game frame rate for the external window.</param>
        /// <param name="availability">The availability code from <see cref="ExternalDisplayAvailability"/>.</param>
        public void Configure(bool output, int rotationDegrees, int frameRate, int availability)
        {
            var now = _clock();
            _request = new Request(output, rotationDegrees, frameRate, availability);
            _configPending = true;
            _nextPoll = 0;
            _nextBusyRecheck = now + BusyRecheckInterval;
            FlushConfiguration(now);
        }

        /// <summary>Switches external output off and keeps following ownership until the phone buffer settled.</summary>
        public void Stop()
        {
            Configure(false, _request.RotationDegrees, _request.FrameRate, _request.Availability);
        }

        /// <summary>
        /// Delivers a pending configuration and polls Java at <see cref="PollInterval"/> while external output is
        /// requested, an authorized display may still bind, or the override is held; idle otherwise.
        /// </summary>
        public void OnPreUpdate()
        {
            var now = _clock();
            RecheckBusy(now);
            FlushConfiguration(now);
            if ((!OutputRequested && _ownership is null) || now < _nextPoll || !_pollRetry.IsReady(now))
            {
                return;
            }
            _nextPoll = now + PollInterval;
            try
            {
                var pending = OutputRequested || _authorized != 0 ? _bridge.DisplayPending() : 0;
                if (pending != 0 && pending != _authorized && OutputRequested)
                {
                    Authorize(pending);
                }
                if (_ownership is null)
                {
                    _pollRetry.Succeed();
                    return;
                }
                var session = _bridge.DisplaySession();
                var epoch = _bridge.DisplayEpoch();
                if (_authorized != 0 && (session != 0 || pending != _authorized))
                {
                    // Java bound the authorized display (a positive session, or Returning once it already detached it)
                    // or dropped it; ownership follows the route from here.
                    _authorized = 0;
                }
                _host.Hold = _authorized != 0;
                var restored = _ownership.Update(now, session, epoch);
                _pollRetry.Succeed();
                if (restored)
                {
                    PhoneRestored?.Invoke();
                }
                ReleaseIfSettled();
            }
            catch (Exception e)
            {
                // Without a poll, ownership stays as last confirmed and phone scaling stays as it is.
                _pollRetry.Fail(now);
                _host.Log("Display poll failed: " + e.Message);
            }
        }

        /// <summary>
        /// Checks the renderer availability again while Unity's own secondary display window blocks external output.
        /// That block is temporary: once the window closed, Java is configured as available again, so a connected or
        /// later hotplugged display is offered and authorized as usual instead of staying blocked until the settings
        /// change.
        /// </summary>
        /// <param name="now">The current time in seconds.</param>
        private void RecheckBusy(float now)
        {
            if (!_request.Output || _request.Availability != ExternalDisplayAvailability.SecondaryDisplayActive
                || now < _nextBusyRecheck)
            {
                return;
            }
            _nextBusyRecheck = now + BusyRecheckInterval;
            var availability = _resolveAvailability();
            if (availability == _request.Availability)
            {
                return;
            }
            _host.Log($"External display availability changed from {_request.Availability} to {availability}");
            Configure(_request.Output, _request.RotationDegrees, _request.FrameRate, availability);
        }

        /// <summary>
        /// Authorizes Java to bind a waiting display after checking the renderer availability again and suspending phone
        /// scaling. A blocked renderer tells Java the reason instead, so the display is not bound. When the
        /// authorization cannot reach Java, nothing can bind: an override acquired for it is released again, and the
        /// candidate is authorized again on the poll backoff.
        /// </summary>
        /// <param name="candidate">The waiting display reported by Java.</param>
        /// <exception cref="Exception">The authorization call into Java failed.</exception>
        private void Authorize(long candidate)
        {
            var availability = _resolveAvailability();
            if (availability != ExternalDisplayAvailability.Available)
            {
                _host.Log($"External display {candidate} not authorized: availability {availability}");
                Configure(_request.Output, _request.RotationDegrees, _request.FrameRate, availability);
                return;
            }
            var acquired = false;
            if (_ownership is null)
            {
                // Suspend phone scaling before Java can bind, so an external buffer never becomes the phone baseline.
                _host.SetExternalOverride(true);
                _ownership = new ExternalDisplayOwnership(_host);
                acquired = true;
            }
            _host.Hold = true;
            try
            {
                _bridge.AuthorizeExternalDisplay(candidate);
            }
            catch
            {
                // Java was never authorized, so the display cannot bind and the buffer is still the phone's own; the
                // next poll authorizes the candidate again.
                _host.Hold = false;
                if (acquired)
                {
                    _host.Release(0, 0);
                    _ownership = null;
                }
                throw;
            }
            _authorized = candidate;
            _host.Log($"External display {candidate} authorized");
        }

        /// <summary>Sends the latest configuration to Java on its own backoff.</summary>
        /// <param name="now">The current time in seconds.</param>
        private void FlushConfiguration(float now)
        {
            if (!_configPending || !_configRetry.IsReady(now))
            {
                return;
            }
            try
            {
                _bridge.SetExternalDisplay(_request.Output, _request.RotationDegrees, _request.FrameRate, _request.Availability);
                _configPending = false;
                _configRetry.Succeed();
            }
            catch (Exception e)
            {
                _configRetry.Fail(now);
                _host.Log("Display configuration failed: " + e.Message);
            }
        }

        /// <summary>
        /// Releases the override once Java confirmed that no authorized display may still bind and the phone buffer
        /// settled after the route returned to the phone.
        /// </summary>
        private void ReleaseIfSettled()
        {
            if (_ownership is null || _authorized != 0 || !_ownership.PhoneSettled)
            {
                return;
            }
            _host.Release(_ownership.PhoneWidth, _ownership.PhoneHeight);
            _ownership = null;
        }

        /// <summary>One requested display configuration.</summary>
        private readonly struct Request
        {
            /// <summary>Whether external output is enabled.</summary>
            public readonly bool Output;
            /// <summary>The external rotation in degrees.</summary>
            public readonly int RotationDegrees;
            /// <summary>The game frame rate for the external window.</summary>
            public readonly int FrameRate;
            /// <summary>The availability code.</summary>
            public readonly int Availability;

            /// <summary>Creates a configuration.</summary>
            /// <param name="output">Whether external output is enabled.</param>
            /// <param name="rotationDegrees">The external rotation in degrees.</param>
            /// <param name="frameRate">The game frame rate for the external window.</param>
            /// <param name="availability">The availability code.</param>
            public Request(bool output, int rotationDegrees, int frameRate, int availability)
            {
                Output = output;
                RotationDegrees = rotationDegrees;
                FrameRate = frameRate;
                Availability = availability;
            }
        }

        /// <summary>Keeps the phone-scaler override held while an authorized display may still bind.</summary>
        private sealed class HoldingHost : IExternalDisplayHost
        {
            /// <summary>The Unity display operations.</summary>
            private readonly IExternalDisplayHost _inner;
            /// <summary>Whether the override is currently held.</summary>
            private bool _held;

            /// <summary>Wraps the Unity display operations.</summary>
            /// <param name="inner">The Unity display operations.</param>
            public HoldingHost(IExternalDisplayHost inner)
            {
                _inner = inner;
            }

            /// <summary>Gets or sets whether a release requested by ownership is deferred because Java may still bind.</summary>
            public bool Hold { get; set; }

            /// <inheritdoc/>
            public int ScreenWidth => _inner.ScreenWidth;
            /// <inheritdoc/>
            public int ScreenHeight => _inner.ScreenHeight;
            /// <inheritdoc/>
            public int RenderingWidth => _inner.RenderingWidth;
            /// <inheritdoc/>
            public int RenderingHeight => _inner.RenderingHeight;

            /// <inheritdoc/>
            public void SetResolution(int width, int height)
            {
                _inner.SetResolution(width, height);
            }

            /// <inheritdoc/>
            public void SetExternalOverride(bool active, int validatedPhoneWidth = 0, int validatedPhoneHeight = 0)
            {
                if (active)
                {
                    if (!_held)
                    {
                        _held = true;
                        _inner.SetExternalOverride(true);
                    }
                    return;
                }
                if (!Hold)
                {
                    Release(validatedPhoneWidth, validatedPhoneHeight);
                }
            }

            /// <summary>Releases a held override with the validated phone size.</summary>
            /// <param name="width">The validated phone rendering width.</param>
            /// <param name="height">The validated phone rendering height.</param>
            public void Release(int width, int height)
            {
                if (!_held)
                {
                    return;
                }
                _held = false;
                _inner.SetExternalOverride(false, width, height);
            }

            /// <inheritdoc/>
            public bool TryGetPhoneDisplaySize(out int width, out int height)
            {
                return _inner.TryGetPhoneDisplaySize(out width, out height);
            }

            /// <inheritdoc/>
            public void ReportRenderSize(long session, int width, int height)
            {
                _inner.ReportRenderSize(session, width, height);
            }

            /// <inheritdoc/>
            public void Log(string message)
            {
                _inner.Log(message);
            }
        }
    }
}
