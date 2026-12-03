#nullable enable
using System;

namespace MajdataPlay.Rendering
{
    /// <summary>The display buffer that <see cref="MajAndroidDisplayScaler"/> reads and resizes.</summary>
    internal interface IMajDisplayBuffer
    {
        /// <summary>Gets whether a display is available.</summary>
        bool IsAvailable { get; }
        /// <summary>Gets the screen width used for layout and orientation.</summary>
        int ScreenWidth { get; }
        /// <summary>Gets the screen height used for layout and orientation.</summary>
        int ScreenHeight { get; }
        /// <summary>Gets the current rendering-buffer width.</summary>
        int RenderingWidth { get; }
        /// <summary>Gets the current rendering-buffer height.</summary>
        int RenderingHeight { get; }
        /// <summary>Gets the native display width.</summary>
        int SystemWidth { get; }
        /// <summary>Gets the native display height.</summary>
        int SystemHeight { get; }

        /// <summary>Requests a rendering-buffer size; a rejected request leaves the actual size unchanged.</summary>
        /// <param name="width">The requested width.</param>
        /// <param name="height">The requested height.</param>
        /// <param name="percent">The requested percentage, for diagnostics.</param>
        void SetRenderingResolution(int width, int height, int percent);
    }

    /// <summary>
    /// The state machine behind <see cref="MajAndroidDisplayResolution"/>: scales a display buffer independently
    /// of the scene render scale and restores the original buffer. It has no Unity dependency so that tests can
    /// drive it with a substitute display.
    /// </summary>
    internal sealed class MajAndroidDisplayScaler
    {
        /// <summary>The tolerated deviation between two buffer shapes, as a short-to-long side ratio.</summary>
        private const float ShapeTolerance = .01f;

        /// <summary>The display buffer to read and resize.</summary>
        private readonly IMajDisplayBuffer _buffer;
        /// <summary>Retains the selected reduction while restoring the original buffer.</summary>
        private int _reducedPercent = 100;
        /// <summary>Records whether the original display-buffer size has been captured.</summary>
        private bool _hasBaseline;
        /// <summary>Tracks whether display reduction is currently requested.</summary>
        private bool _reduced;
        /// <summary>Forces a request after a setting, ownership or foreground-state change.</summary>
        private bool _refreshRequested;
        /// <summary>Stores the buffer width before the first scaling request.</summary>
        private int _baselineWidth;
        /// <summary>Stores the buffer height before the first scaling request.</summary>
        private int _baselineHeight;
        /// <summary>Caches the screen width used to detect orientation or surface changes.</summary>
        private int _screenWidth;
        /// <summary>Caches the screen height used to detect orientation or surface changes.</summary>
        private int _screenHeight;
        /// <summary>Stores the last requested buffer width to avoid repeated API calls.</summary>
        private int _requestedWidth;
        /// <summary>Stores the last requested buffer height to avoid repeated API calls.</summary>
        private int _requestedHeight;
        /// <summary>Stores the percentage of the last request, which identifies this scaler's own reductions.</summary>
        private int _requestedPercent = 100;
        /// <summary>Defers every buffer write and baseline capture while another display owner is active.</summary>
        private bool _externalOverride;

        /// <summary>Creates a scaler for a display buffer.</summary>
        /// <param name="buffer">The display buffer to read and resize.</param>
        /// <exception cref="ArgumentNullException"><paramref name="buffer"/> is null.</exception>
        public MajAndroidDisplayScaler(IMajDisplayBuffer buffer)
        {
            _buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
        }

        /// <summary>Gets scaling status from actual display dimensions rather than assuming a request succeeded.</summary>
        public MajSystemScalingStatus Status
        {
            get
            {
                if (!_hasBaseline)
                {
                    return _reduced ? MajSystemScalingStatus.Unconfirmed : MajSystemScalingStatus.Disabled;
                }
                var matches = _buffer.IsAvailable && _buffer.RenderingWidth == _requestedWidth
                    && _buffer.RenderingHeight == _requestedHeight;
                if (_reduced)
                {
                    return matches && !_refreshRequested
                        ? MajSystemScalingStatus.Active : MajSystemScalingStatus.Unconfirmed;
                }
                return matches ? MajSystemScalingStatus.Disabled : MajSystemScalingStatus.Restoring;
            }
        }

        /// <summary>Requests a reduced display buffer, or restores it at 100 percent.</summary>
        /// <param name="percent">The requested native-display percentage, clamped to 10 through 100.</param>
        public void Configure(int percent)
        {
            percent = Math.Clamp(percent, 10, 100);
            if (percent == 100)
            {
                Restore();
                return;
            }
            if (_reduced && _reducedPercent == percent)
            {
                return;
            }
            _reducedPercent = percent;
            _reduced = true;
            _refreshRequested = true;
            // Startup may precede surface creation; Tick retries the retained request.
            // An external owner's buffer must never become the phone baseline.
            if (_externalOverride || !TryCaptureBaseline())
            {
                return;
            }
            ApplyRequestedSize();
        }

        /// <summary>Restores the buffer dimensions captured before display scaling began.</summary>
        public void Restore()
        {
            if (!_reduced)
            {
                return;
            }
            _reduced = false;
            if (!_hasBaseline)
            {
                _refreshRequested = false;
                return;
            }
            _refreshRequested = true;
            if (_externalOverride)
            {
                // Releasing the override requests the baseline again.
                return;
            }
            ApplyRequestedSize();
        }

        /// <summary>
        /// Suspends or resumes display-buffer writes while another component owns the output size,
        /// such as a game surface presented on an external display.
        /// </summary>
        /// <param name="active">True to defer writes and baseline capture; false to reapply the retained preference.</param>
        /// <param name="validatedBaselineWidth">
        /// When releasing, the width of a phone buffer the other owner validated, which replaces the baseline that
        /// 100 percent restores; zero keeps the current baseline. Ignored when suspending.
        /// </param>
        /// <param name="validatedBaselineHeight">
        /// When releasing, the height of the validated phone buffer; zero keeps the current baseline. Ignored when
        /// suspending.
        /// </param>
        public void SetExternalOverride(bool active, int validatedBaselineWidth = 0, int validatedBaselineHeight = 0)
        {
            if (_externalOverride == active)
            {
                return;
            }
            _externalOverride = active;
            if (active)
            {
                return;
            }
            if (validatedBaselineWidth > 0 && validatedBaselineHeight > 0)
            {
                // Before the request is cleared: it tells whether the validated buffer is this scaler's own reduction.
                AdoptValidatedBaseline(validatedBaselineWidth, validatedBaselineHeight);
            }
            // The other owner may have resized the buffer. Request the retained reduction, or the captured
            // baseline at 100 percent, again: Status then compares against a real request, never 0x0.
            _screenWidth = _screenHeight = 0;
            _requestedWidth = _requestedHeight = 0;
            if (_hasBaseline)
            {
                _refreshRequested = true;
            }
        }

        /// <summary>Schedules reapplication after foregrounding can recreate the display surface.</summary>
        public void RequestRefresh()
        {
            if (_hasBaseline && _reduced)
            {
                _refreshRequested = true;
            }
        }

        /// <summary>Applies pending display-size requests after startup, orientation changes or foreground refresh.</summary>
        public void Tick()
        {
            if (_externalOverride)
            {
                return;
            }
            if (!_hasBaseline && (!_reduced || !TryCaptureBaseline()))
            {
                return;
            }
            if (_reduced || _refreshRequested)
            {
                ApplyRequestedSize();
            }
        }

        /// <summary>Captures the original buffer once, including across asynchronous restore requests.</summary>
        /// <returns>True when valid baseline dimensions are available.</returns>
        private bool TryCaptureBaseline()
        {
            if (_hasBaseline)
            {
                return true;
            }
            if (!_buffer.IsAvailable || _buffer.RenderingWidth <= 0 || _buffer.RenderingHeight <= 0)
            {
                return false;
            }
            // Keep the original buffer, not an in-flight reduced or restored surface.
            _baselineWidth = _buffer.RenderingWidth;
            _baselineHeight = _buffer.RenderingHeight;
            _hasBaseline = true;
            return true;
        }

        /// <summary>
        /// Replaces the baseline with a phone buffer that the other owner validated before releasing the override. A
        /// baseline captured while phone scaling was still released may be a stale buffer that another owner left behind
        /// before the owner noticed it, so 100 percent always restores the validated phone buffer instead.
        /// </summary>
        /// <param name="width">The validated phone buffer width.</param>
        /// <param name="height">The validated phone buffer height.</param>
        private void AdoptValidatedBaseline(int width, int height)
        {
            if (!_hasBaseline && !_reduced)
            {
                // Scaling never started: the first reduction captures the settled phone buffer, and 100 percent writes nothing.
                return;
            }
            if (_requestedPercent < 100 && width == _requestedWidth && height == _requestedHeight)
            {
                // The validated buffer is this scaler's own reduction, which landed before the override began. Keep an
                // earlier baseline of the same shape; a baseline of another shape is stale, so use the native size.
                if (_hasBaseline && SameShape(_baselineWidth, _baselineHeight, width, height))
                {
                    return;
                }
                var nativeWidth = _buffer.SystemWidth;
                var nativeHeight = _buffer.SystemHeight;
                if (nativeWidth <= 0 || nativeHeight <= 0)
                {
                    return;
                }
                var portrait = width <= height;
                width = portrait ? Math.Min(nativeWidth, nativeHeight) : Math.Max(nativeWidth, nativeHeight);
                height = portrait ? Math.Max(nativeWidth, nativeHeight) : Math.Min(nativeWidth, nativeHeight);
            }
            _baselineWidth = width;
            _baselineHeight = height;
            _hasBaseline = true;
        }

        /// <summary>Returns whether two buffers have the same orientation and aspect ratio.</summary>
        /// <param name="width">The first width.</param>
        /// <param name="height">The first height.</param>
        /// <param name="otherWidth">The second width.</param>
        /// <param name="otherHeight">The second height.</param>
        /// <returns>True when the orientation matches and the side ratios differ by at most <see cref="ShapeTolerance"/>.</returns>
        private static bool SameShape(int width, int height, int otherWidth, int otherHeight)
        {
            if (width <= 0 || height <= 0 || otherWidth <= 0 || otherHeight <= 0 || (width > height) != (otherWidth > otherHeight))
            {
                return false;
            }
            var ratio = Math.Min(width, height) / (float)Math.Max(width, height);
            var otherRatio = Math.Min(otherWidth, otherHeight) / (float)Math.Max(otherWidth, otherHeight);
            return Math.Abs(ratio - otherRatio) <= ShapeTolerance;
        }

        /// <summary>Applies a changed size once without compounding an earlier scaling request.</summary>
        private void ApplyRequestedSize()
        {
            var screenWidth = _buffer.ScreenWidth;
            var screenHeight = _buffer.ScreenHeight;
            if (screenWidth <= 0 || screenHeight <= 0)
            {
                return;
            }
            var refresh = _refreshRequested;
            if (!refresh && _screenWidth == screenWidth && _screenHeight == screenHeight)
            {
                return;
            }
            if (!_buffer.IsAvailable)
            {
                return;
            }
            _refreshRequested = false;
            _screenWidth = screenWidth;
            _screenHeight = screenHeight;
            // Reduce from native dimensions, but restore the preexisting buffer.
            // Reusing one baseline would compound Unity Fixed DPI or system scaling.
            var nativeWidth = _buffer.SystemWidth;
            var nativeHeight = _buffer.SystemHeight;
            var hasNativeSize = nativeWidth > 0 && nativeHeight > 0;
            var width = _reduced && hasNativeSize ? nativeWidth : _baselineWidth;
            var height = _reduced && hasNativeSize ? nativeHeight : _baselineHeight;
            if ((width > height) != (screenWidth > screenHeight))
            {
                var previousWidth = width;
                width = height;
                height = previousWidth;
            }
            var percent = _reduced ? _reducedPercent : 100;
            width = Math.Max(1, width * percent / 100);
            height = Math.Max(1, height * percent / 100);
            var sameRequest = width == _requestedWidth && height == _requestedHeight;
            if (sameRequest && (!refresh || (_buffer.RenderingWidth == width && _buffer.RenderingHeight == height)))
            {
                return;
            }
            _requestedWidth = width;
            _requestedHeight = height;
            _requestedPercent = percent;
            _buffer.SetRenderingResolution(width, height, percent);
        }
    }
}
