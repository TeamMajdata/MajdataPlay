#nullable enable
using System;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Routes Unity's output between the phone and an external display. The phone-scaler override is acquired before
    /// Java may bind an external surface and stays held while external output is requested; after output is switched off
    /// or the feature stops, ownership is followed until the phone buffer settles, and only then is the override released
    /// with the validated phone size. The class has no Unity dependency so that tests can run it directly.
    /// </summary>
    internal sealed class ExternalDisplaySession
    {
        /// <summary>The interval between display-session polls, in seconds.</summary>
        public const float PollInterval = .1f;

        /// <summary>The Java session.</summary>
        private readonly IAndroidDashboardBridge _bridge;
        /// <summary>The Unity display operations, wrapped so that the override stays held while output is requested.</summary>
        private readonly HoldingHost _host;
        /// <summary>Returns the current unscaled time in seconds.</summary>
        private readonly Func<float> _clock;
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
        /// <summary>The time of the next display poll.</summary>
        private float _nextPoll;

        /// <summary>Creates the session; nothing is acquired until <see cref="Configure"/> requests output.</summary>
        /// <param name="bridge">The Java session.</param>
        /// <param name="host">The Unity display operations.</param>
        /// <param name="clock">Returns the current unscaled time in seconds.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public ExternalDisplaySession(IAndroidDashboardBridge bridge, IExternalDisplayHost host, Func<float> clock)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            _host = new HoldingHost(host ?? throw new ArgumentNullException(nameof(host)));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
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
        /// Requests a display configuration. When output may bind, the override is acquired first; Java receives the
        /// request on this call or, after a failure, on its retry.
        /// </summary>
        /// <param name="output">Whether external output is enabled.</param>
        /// <param name="rotationDegrees">The external rotation: 90 or 270.</param>
        /// <param name="frameRate">The game frame rate for the external window.</param>
        /// <param name="availability">The availability code from <see cref="ExternalDisplayAvailability"/>.</param>
        public void Configure(bool output, int rotationDegrees, int frameRate, int availability)
        {
            _request = new Request(output, rotationDegrees, frameRate, availability);
            _host.Hold = OutputRequested;
            if (OutputRequested && _ownership is null)
            {
                // Suspend phone scaling before Java can bind, so an external buffer never becomes the phone baseline.
                _host.SetExternalOverride(true);
                _ownership = new ExternalDisplayOwnership(_host);
                _nextPoll = 0;
            }
            else if (!OutputRequested)
            {
                ReleaseIfSettled();
            }
            _configPending = true;
            FlushConfiguration(_clock());
        }

        /// <summary>Switches external output off and keeps following ownership until the phone buffer settled.</summary>
        public void Stop()
        {
            Configure(false, _request.RotationDegrees, _request.FrameRate, _request.Availability);
        }

        /// <summary>Delivers a pending configuration and polls ownership at <see cref="PollInterval"/>; idle without a held override.</summary>
        public void OnPreUpdate()
        {
            var now = _clock();
            FlushConfiguration(now);
            if (_ownership is null || now < _nextPoll || !_pollRetry.IsReady(now))
            {
                return;
            }
            _nextPoll = now + PollInterval;
            try
            {
                var session = _bridge.DisplaySession();
                var epoch = _bridge.DisplayEpoch();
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
                // Without a poll, ownership stays as last confirmed and phone scaling stays suspended.
                _pollRetry.Fail(now);
                _host.Log("Display poll failed: " + e.Message);
            }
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

        /// <summary>Releases the override once output is no longer requested and the phone buffer settled.</summary>
        private void ReleaseIfSettled()
        {
            if (_ownership is null || OutputRequested || !_ownership.PhoneSettled)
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

        /// <summary>Keeps the phone-scaler override held while external output is requested.</summary>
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

            /// <summary>Gets or sets whether a release requested by ownership is deferred because output is requested.</summary>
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
