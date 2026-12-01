using UnityEngine;
#nullable enable

namespace MajdataPlay.Rendering
{
    /// <summary>
    /// Scales Android's display buffer independently of the scene render scale.
    /// Camera projection, Canvas layout and input coordinates remain owned by Unity.
    /// The state machine lives in <see cref="MajAndroidDisplayScaler"/>.
    /// </summary>
    public static class MajAndroidDisplayResolution
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>The scaler that owns the Android display buffer.</summary>
        private static readonly MajAndroidDisplayScaler _scaler = new MajAndroidDisplayScaler(new MainDisplayBuffer());
#endif

        /// <summary>Gets scaling status from actual display dimensions rather than assuming a request succeeded.</summary>
        public static MajSystemScalingStatus Status
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return _scaler.Status;
#else
                return MajSystemScalingStatus.Unsupported;
#endif
            }
        }

        /// <summary>Requests a reduced Android display buffer, or restores it at 100 percent.</summary>
        /// <param name="percent">The requested native-display percentage, clamped to 10 through 100.</param>
        public static void Configure(int percent)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _scaler.Configure(percent);
#endif
        }

        /// <summary>Restores the buffer dimensions captured before display scaling began.</summary>
        public static void Restore()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _scaler.Restore();
#endif
        }

        /// <summary>
        /// Suspends or resumes display-buffer writes while another component owns the output size,
        /// such as a game surface presented on an external display.
        /// </summary>
        /// <param name="active">True to defer writes and baseline capture; false to reapply the retained preference.</param>
        /// <param name="validatedBaselineWidth">
        /// When releasing, the width of a phone buffer the other owner validated, which becomes the size that 100 percent
        /// restores; zero keeps the current baseline. Ignored when suspending.
        /// </param>
        /// <param name="validatedBaselineHeight">
        /// When releasing, the height of the validated phone buffer; zero keeps the current baseline. Ignored when
        /// suspending.
        /// </param>
        public static void SetExternalOverride(bool active, int validatedBaselineWidth = 0, int validatedBaselineHeight = 0)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _scaler.SetExternalOverride(active, validatedBaselineWidth, validatedBaselineHeight);
#endif
        }

        /// <summary>Schedules reapplication after foregrounding can recreate the Android display surface.</summary>
        public static void RequestRefresh()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _scaler.RequestRefresh();
#endif
        }

        /// <summary>Applies pending display-size requests after startup, orientation changes or foreground refresh.</summary>
        public static void Tick()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _scaler.Tick();
#endif
        }

        /// <summary>Gets the actual display-buffer size for rendering without changing layout or touch coordinates.</summary>
        /// <param name="width">Receives the positive rendering-buffer width.</param>
        /// <param name="height">Receives the positive rendering-buffer height.</param>
        internal static void GetRenderingSize(out int width, out int height)
        {
            width = Mathf.Max(1, Screen.width);
            height = Mathf.Max(1, Screen.height);
#if UNITY_ANDROID && !UNITY_EDITOR
            var display = Display.main;
            if (display != null && display.renderingWidth > 0 && display.renderingHeight > 0)
            {
                width = display.renderingWidth;
                height = display.renderingHeight;
            }
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Exposes Unity's main display and screen to <see cref="MajAndroidDisplayScaler"/>.</summary>
        private sealed class MainDisplayBuffer : IMajDisplayBuffer
        {
            /// <inheritdoc/>
            public bool IsAvailable => Display.main != null;
            /// <inheritdoc/>
            public int ScreenWidth => Screen.width;
            /// <inheritdoc/>
            public int ScreenHeight => Screen.height;
            /// <inheritdoc/>
            public int RenderingWidth => Display.main?.renderingWidth ?? 0;
            /// <inheritdoc/>
            public int RenderingHeight => Display.main?.renderingHeight ?? 0;
            /// <inheritdoc/>
            public int SystemWidth => Display.main?.systemWidth ?? 0;
            /// <inheritdoc/>
            public int SystemHeight => Display.main?.systemHeight ?? 0;

            /// <inheritdoc/>
            public void SetRenderingResolution(int width, int height, int percent)
            {
                try
                {
                    Display.main.SetRenderingResolution(width, height);
                }
                catch (System.Exception exception) when (exception is UnityException
                    || exception is System.ArgumentException || exception is System.NotSupportedException)
                {
                    Debug.LogWarning($"MRP: display scaling request {percent}% was rejected; retaining actual display dimensions. {exception.Message}");
                }
            }
        }
#endif
    }
}
