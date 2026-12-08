#nullable enable
using System;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>The Unity display operations that <see cref="ExternalDisplayOwnership"/> reads and requests.</summary>
    internal interface IExternalDisplayHost
    {
        /// <summary>Gets the current screen width, which follows the phone buffer while the phone owns the output.</summary>
        int ScreenWidth { get; }
        /// <summary>Gets the current screen height, which follows the phone buffer while the phone owns the output.</summary>
        int ScreenHeight { get; }
        /// <summary>Gets the rendering width of the main display.</summary>
        int RenderingWidth { get; }
        /// <summary>Gets the rendering height of the main display.</summary>
        int RenderingHeight { get; }

        /// <summary>Requests a render buffer size.</summary>
        /// <param name="width">The requested width.</param>
        /// <param name="height">The requested height.</param>
        void SetResolution(int width, int height);

        /// <summary>Suspends or resumes phone display-buffer scaling.</summary>
        /// <param name="active">True while phone scaling must not touch the buffer.</param>
        /// <param name="validatedPhoneWidth">
        /// When resuming, the validated phone rendering-buffer width, which becomes the size that phone scaling restores at
        /// 100 percent; zero while suspending.
        /// </param>
        /// <param name="validatedPhoneHeight">
        /// When resuming, the validated phone rendering-buffer height; zero while suspending.
        /// </param>
        void SetExternalOverride(bool active, int validatedPhoneWidth = 0, int validatedPhoneHeight = 0);

        /// <summary>Reads the phone display's real size; only called while the phone owns the output.</summary>
        /// <param name="width">Receives the width in pixels.</param>
        /// <param name="height">Receives the height in pixels.</param>
        /// <returns>True when a positive size is available.</returns>
        bool TryGetPhoneDisplaySize(out int width, out int height);

        /// <summary>Reports the settled external render size to the native display session.</summary>
        /// <param name="session">The native display session.</param>
        /// <param name="width">The render width.</param>
        /// <param name="height">The render height.</param>
        void ReportRenderSize(long session, int width, int height);

        /// <summary>Writes an informational log message.</summary>
        /// <param name="message">The message.</param>
        void Log(string message);
    }

    /// <summary>
    /// Follows which display owns Unity's output and coordinates the render buffer with it. Phone display scaling stays
    /// suspended until a settled phone buffer is confirmed, so an external buffer never becomes the phone baseline. While
    /// the output returns to the phone (<see cref="Returning"/>), Unity may have no phone render target yet: neither
    /// display is resized and scaling stays suspended until Java confirmed the phone surface. The class has no Unity
    /// dependency so that tests can drive it with a substitute display.
    /// </summary>
    internal sealed class ExternalDisplayOwnership
    {
        /// <summary>The time a new surface or restored phone buffer is given to settle, in seconds.</summary>
        public const float SettleTime = .5f;
        /// <summary>
        /// The time the phone buffer may keep the former external size before the phone's real size is requested, in
        /// seconds.
        /// </summary>
        public const float StaleBufferTimeout = 2f;
        /// <summary>The cabinet render width requested for a non-9:16 external buffer.</summary>
        public const int CabinetWidth = 1080;
        /// <summary>The cabinet render height requested for a non-9:16 external buffer.</summary>
        public const int CabinetHeight = 1920;
        /// <summary>The tolerated deviation from the 9:16 cabinet aspect ratio.</summary>
        private const float CabinetAspectTolerance = .002f;
        /// <summary>The tolerated deviation between a phone buffer and the phone display aspect ratio.</summary>
        private const float PhoneAspectTolerance = .01f;
        /// <summary>The route epoch Java reports before its display owner published any surface change.</summary>
        public const long NoRouteEpoch = 0;
        /// <summary>
        /// The display session Java reports after Unity accepted the detach of an external surface and before the phone
        /// surface was confirmed: no display may be resized and phone scaling stays suspended.
        /// </summary>
        public const long Returning = -1;

        /// <summary>The confirmed owner of Unity's output.</summary>
        private enum Owner
        {
            /// <summary>No display session was read yet; phone scaling stays suspended.</summary>
            Unknown,
            /// <summary>The phone owns Unity's output.</summary>
            Phone,
            /// <summary>An external display session owns Unity's output.</summary>
            External,
            /// <summary>The output returns to the phone, whose surface is not confirmed yet.</summary>
            Returning,
        }

        /// <summary>The Unity display operations.</summary>
        private readonly IExternalDisplayHost _host;
        /// <summary>The confirmed owner of Unity's output.</summary>
        private Owner _owner = Owner.Unknown;
        /// <summary>The current native display session, or zero while the phone owns the output.</summary>
        private long _session;
        /// <summary>The time from which the next buffer sample may be taken.</summary>
        private float _nextSample;
        /// <summary>The previous buffer width sample; two matching samples confirm a size.</summary>
        private int _candidateWidth;
        /// <summary>The previous buffer height sample; two matching samples confirm a size.</summary>
        private int _candidateHeight;
        /// <summary>
        /// Records whether Unity's output returned from an external session, however short and even one that started
        /// and ended between two polls, so the phone rendering buffer must match the phone display before it may become
        /// the phone baseline.
        /// </summary>
        private bool _validatePhoneBuffer;
        /// <summary>The external render width last reported.</summary>
        private int _reportedWidth;
        /// <summary>The external render height last reported.</summary>
        private int _reportedHeight;
        /// <summary>Records whether the cabinet size has been requested in this session.</summary>
        private bool _resolutionRequested;
        /// <summary>Records whether the phone buffer must be restored after the session.</summary>
        private bool _restoreResolution;
        /// <summary>The phone display size read once per phone ownership, or zero.</summary>
        private int _phoneDisplayWidth;
        /// <summary>The phone display height read once per phone ownership, or zero.</summary>
        private int _phoneDisplayHeight;
        /// <summary>The time the phone buffer was first seen with a shape other than the phone display's, or a negative value.</summary>
        private float _staleSince = -1;
        /// <summary>Records whether the phone's real size was requested for a stale buffer in this phone ownership.</summary>
        private bool _phoneSizeRequested;
        /// <summary>The last native display-route epoch observed, or <see cref="NoRouteEpoch"/>.</summary>
        private long _routeEpoch = NoRouteEpoch;

        /// <summary>Creates the ownership state for a display.</summary>
        /// <param name="host">The Unity display operations.</param>
        /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
        public ExternalDisplayOwnership(IExternalDisplayHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>Gets whether an external display session owns Unity's output.</summary>
        public bool ExternalActive { get; private set; }
        /// <summary>Gets whether the phone buffer settled and phone scaling was released.</summary>
        public bool PhoneSettled { get; private set; }
        /// <summary>
        /// Gets the settled phone rendering-buffer width, then the phone screen width while the phone keeps the output,
        /// or zero. It is restored after an external session.
        /// </summary>
        public int PhoneWidth { get; private set; }
        /// <summary>
        /// Gets the settled phone rendering-buffer height, then the phone screen height while the phone keeps the
        /// output, or zero.
        /// </summary>
        public int PhoneHeight { get; private set; }

        /// <summary>Advances the state with one display-session poll.</summary>
        /// <param name="now">The current time, in seconds.</param>
        /// <param name="session">
        /// The native display session: positive while an external display owns the output, <see cref="Returning"/>
        /// while the output returns to the phone, or zero once the phone owns the output.
        /// </param>
        /// <param name="routeEpoch">
        /// The native display-route epoch, which changes with every surface change Java queued to Unity, or
        /// <see cref="NoRouteEpoch"/> before the first one.
        /// </param>
        /// <returns>True when the phone buffer settled in this call and phone scaling was released.</returns>
        public bool Update(float now, long session, long routeEpoch)
        {
            ObserveRoute(now, session, routeEpoch);
            if (session == 0)
            {
                return UpdatePhone(now);
            }
            if (session < 0)
            {
                UpdateReturning();
                return false;
            }
            UpdateExternal(now, session);
            return false;
        }

        /// <summary>
        /// Handles a poll in which the output returns to the phone: phone scaling stays suspended, no external layout is
        /// active, and no buffer is sampled or resized until the phone surface is confirmed.
        /// </summary>
        private void UpdateReturning()
        {
            if (_owner == Owner.Returning)
            {
                return;
            }
            _owner = Owner.Returning;
            ExternalActive = false;
            PhoneSettled = false;
            _session = 0;
            _candidateWidth = _candidateHeight = 0;
            // The buffer may still have the former external size once the phone surface is back.
            _validatePhoneBuffer = true;
            _host.SetExternalOverride(true);
            _host.Log("Display returning to the phone; waiting for the phone surface");
        }

        /// <summary>
        /// Notices a display-route change from Java's route history. An external session that started and ended
        /// between two polls never shows a session, but it changes the epoch and may have left its size in the buffer.
        /// </summary>
        /// <param name="now">The current time, in seconds.</param>
        /// <param name="session">
        /// The native display session, <see cref="Returning"/>, or zero while the phone owns the output.
        /// </param>
        /// <param name="routeEpoch">The native display-route epoch, or <see cref="NoRouteEpoch"/>.</param>
        private void ObserveRoute(float now, long session, long routeEpoch)
        {
            // A replaced display owner starts again at NoRouteEpoch; its first route change has a new, larger epoch.
            if (routeEpoch == NoRouteEpoch || routeEpoch == _routeEpoch)
            {
                return;
            }
            _routeEpoch = routeEpoch;
            // Whichever display owns the output now, the phone buffer must match the phone display before it settles.
            _validatePhoneBuffer = true;
            if (_owner != Owner.Phone || session != 0)
            {
                // The next phone poll starts a new phone ownership, or the external session is followed directly.
                return;
            }
            // The phone kept the output at both polls: suspend phone scaling again and validate a new phone ownership.
            _host.SetExternalOverride(true);
            BeginPhoneOwnership(now);
            _host.Log($"Display route changed between polls (epoch {routeEpoch}); validating the phone rendering buffer");
        }

        /// <summary>Handles a poll in which the phone owns Unity's output.</summary>
        /// <param name="now">The current time, in seconds.</param>
        /// <returns>True when the phone buffer settled in this call.</returns>
        private bool UpdatePhone(float now)
        {
            if (_owner != Owner.Phone)
            {
                BeginPhoneOwnership(now);
                return false;
            }
            if (now < _nextSample)
            {
                return false;
            }
            if (_restoreResolution)
            {
                // The cabinet size was requested before any phone buffer was observed, for example with a
                // monitor attached at launch: restore the phone's real size, read while the phone owns the output.
                if (!TryGetPhoneSize(out var nativeWidth, out var nativeHeight))
                {
                    return false;
                }
                _host.SetResolution(nativeWidth, nativeHeight);
                _restoreResolution = false;
                _candidateWidth = _candidateHeight = 0;
                _nextSample = now + SettleTime;
                _host.Log($"Phone render size restored: {nativeWidth}x{nativeHeight}");
                return false;
            }
            if (PhoneSettled)
            {
                // The restore target follows the screen, including orientation changes, while the phone keeps the output.
                if (_host.ScreenWidth > 0 && _host.ScreenHeight > 0)
                {
                    PhoneWidth = _host.ScreenWidth;
                    PhoneHeight = _host.ScreenHeight;
                }
                return false;
            }
            // Validate the rendering buffer the phone display scaler captures as its baseline. The screen size can
            // already report the phone while the rendering buffer still has the former external size.
            var width = _host.RenderingWidth;
            var height = _host.RenderingHeight;
            if (width <= 0 || height <= 0)
            {
                return false;
            }
            if (width != _candidateWidth || height != _candidateHeight)
            {
                // Require two matching samples, as for an external surface.
                _candidateWidth = width;
                _candidateHeight = height;
                return false;
            }
            if (_validatePhoneBuffer && !MatchesPhoneDisplay(width, height, out var phoneWidth, out var phoneHeight))
            {
                // The buffer still has another shape than the phone display, for example the former external size,
                // also after a session too short to sample it: wait for the phone buffer, and request the phone's real
                // size once if it does not arrive.
                if (_staleSince < 0)
                {
                    _staleSince = now;
                }
                if (!_phoneSizeRequested && phoneWidth > 0 && phoneHeight > 0 && now - _staleSince >= StaleBufferTimeout)
                {
                    _phoneSizeRequested = true;
                    _host.SetResolution(phoneWidth, phoneHeight);
                    _candidateWidth = _candidateHeight = 0;
                    _nextSample = now + SettleTime;
                    _host.Log($"Phone render size requested: {phoneWidth}x{phoneHeight} (stale {width}x{height})");
                }
                return false;
            }
            PhoneWidth = width;
            PhoneHeight = height;
            PhoneSettled = true;
            _validatePhoneBuffer = false;
            // The phone buffer has settled: upstream display scaling and the phone refresh request own it again. Scaling
            // may have captured a stale buffer before this poll noticed the route change, so 100 percent restores the
            // validated buffer instead.
            _host.SetExternalOverride(false, width, height);
            return true;
        }

        /// <summary>
        /// Starts a phone ownership: the phone buffer is sampled again after <see cref="SettleTime"/>, and phone scaling
        /// stays suspended until it settles.
        /// </summary>
        /// <param name="now">The current time, in seconds.</param>
        private void BeginPhoneOwnership(float now)
        {
            _owner = Owner.Phone;
            ExternalActive = false;
            PhoneSettled = false;
            _session = 0;
            _candidateWidth = _candidateHeight = 0;
            _phoneDisplayWidth = _phoneDisplayHeight = 0;
            _staleSince = -1;
            _phoneSizeRequested = false;
            if (_restoreResolution && PhoneWidth > 0 && PhoneHeight > 0)
            {
                _host.SetResolution(PhoneWidth, PhoneHeight);
                _restoreResolution = false;
            }
            // Only use a settled phone buffer, not the frame immediately after restoring it.
            _nextSample = now + SettleTime;
        }

        /// <summary>Handles a poll in which an external display session owns Unity's output.</summary>
        /// <param name="now">The current time, in seconds.</param>
        /// <param name="session">The current native display session.</param>
        private void UpdateExternal(float now, long session)
        {
            if (_owner != Owner.External)
            {
                _owner = Owner.External;
                ExternalActive = true;
                PhoneSettled = false;
                // Any external session may leave its size in the buffer, even one that ends before it was sampled.
                _validatePhoneBuffer = true;
                _host.SetExternalOverride(true);
            }
            if (session != _session)
            {
                // Phone dimensions are never sampled here: the main display may already describe the external surface.
                _session = session;
                _candidateWidth = _candidateHeight = _reportedWidth = _reportedHeight = 0;
                _resolutionRequested = false;
                _nextSample = now + SettleTime;
                return;
            }
            if (now < _nextSample)
            {
                return;
            }
            var width = _host.RenderingWidth;
            var height = _host.RenderingHeight;
            if (width <= 0 || height <= 0)
            {
                return;
            }
            if (width != _candidateWidth || height != _candidateHeight)
            {
                // Require two matching samples after surface attachment.
                _candidateWidth = width;
                _candidateHeight = height;
                return;
            }
            // Keep a valid 9:16 buffer at its existing resolution. Only a
            // phone-shaped or landscape buffer needs a one-time size request.
            if (!_resolutionRequested
                && Math.Abs(width / (float)height - CabinetWidth / (float)CabinetHeight) > CabinetAspectTolerance)
            {
                _resolutionRequested = _restoreResolution = true;
                _host.SetResolution(CabinetWidth, CabinetHeight);
                _nextSample = now + SettleTime;
                _candidateWidth = _candidateHeight = 0;
                _host.Log($"External render size requested: {CabinetWidth}x{CabinetHeight} (was {width}x{height})");
                return;
            }
            if (width == _reportedWidth && height == _reportedHeight)
            {
                return;
            }
            // Report the observed size; Java validates the session again on its UI thread.
            _host.ReportRenderSize(session, width, height);
            _reportedWidth = width;
            _reportedHeight = height;
            _host.Log($"External render size: {width}x{height}, session={session}");
        }

        /// <summary>
        /// Returns whether a phone-owned rendering buffer has the phone display's orientation and aspect ratio. Only the
        /// shape is compared, so a buffer that Unity's Fixed DPI or system scaling made smaller still matches.
        /// </summary>
        /// <param name="width">The observed rendering-buffer width.</param>
        /// <param name="height">The observed rendering-buffer height.</param>
        /// <param name="phoneWidth">Receives the phone's real width, oriented like the screen, or zero.</param>
        /// <param name="phoneHeight">Receives the phone's real height, oriented like the screen, or zero.</param>
        /// <returns>
        /// True when the buffer may become the phone baseline; false while it has another shape or the phone's size is
        /// unavailable, because an unvalidated buffer may still be the former external one.
        /// </returns>
        private bool MatchesPhoneDisplay(int width, int height, out int phoneWidth, out int phoneHeight)
        {
            if (!TryGetPhoneSize(out phoneWidth, out phoneHeight))
            {
                return false;
            }
            return (width > height) == (phoneWidth > phoneHeight)
                && Math.Abs(Portrait(width, height) - Portrait(phoneWidth, phoneHeight)) <= PhoneAspectTolerance;
        }

        /// <summary>Reads the phone's real size once per phone ownership, oriented like the current screen.</summary>
        /// <param name="width">Receives the width.</param>
        /// <param name="height">Receives the height.</param>
        /// <returns>True when valid dimensions are available.</returns>
        private bool TryGetPhoneSize(out int width, out int height)
        {
            if (_phoneDisplayWidth <= 0 || _phoneDisplayHeight <= 0)
            {
                if (!_host.TryGetPhoneDisplaySize(out _phoneDisplayWidth, out _phoneDisplayHeight)
                    || _phoneDisplayWidth <= 0 || _phoneDisplayHeight <= 0)
                {
                    _phoneDisplayWidth = _phoneDisplayHeight = 0;
                    width = height = 0;
                    return false;
                }
            }
            width = _phoneDisplayWidth;
            height = _phoneDisplayHeight;
            var screenWidth = _host.ScreenWidth;
            var screenHeight = _host.ScreenHeight;
            if (screenWidth > 0 && screenHeight > 0 && (width > height) != (screenWidth > screenHeight))
            {
                (width, height) = (height, width);
            }
            return true;
        }

        /// <summary>Returns the short-to-long side ratio, independent of orientation.</summary>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <returns>The ratio in (0, 1].</returns>
        private static float Portrait(int width, int height)
        {
            return Math.Min(width, height) / (float)Math.Max(width, height);
        }
    }
}
