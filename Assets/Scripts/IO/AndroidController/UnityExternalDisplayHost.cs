#nullable enable
using System;
using MajdataPlay.Diagnostics;
using MajdataPlay.Rendering;
using UnityEngine;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// The Unity side of <see cref="ExternalDisplayOwnership"/>: screen and rendering-buffer sizes, resolution requests,
    /// the phone-scaler override of <see cref="MajAndroidDisplayResolution"/>, and the Java display queries.
    /// </summary>
    internal sealed class UnityExternalDisplayHost : IExternalDisplayHost
    {
        /// <summary>The Java session.</summary>
        private readonly IAndroidDashboardBridge _bridge;

        /// <summary>Creates the host.</summary>
        /// <param name="bridge">The Java session.</param>
        public UnityExternalDisplayHost(IAndroidDashboardBridge bridge)
        {
            _bridge = bridge;
        }

        /// <inheritdoc/>
        public int ScreenWidth => Screen.width;
        /// <inheritdoc/>
        public int ScreenHeight => Screen.height;
        /// <inheritdoc/>
        public int RenderingWidth => Display.main.renderingWidth;
        /// <inheritdoc/>
        public int RenderingHeight => Display.main.renderingHeight;

        /// <inheritdoc/>
        public void SetResolution(int width, int height)
        {
            Screen.SetResolution(width, height, Screen.fullScreen);
        }

        /// <inheritdoc/>
        public void SetExternalOverride(bool active, int validatedPhoneWidth = 0, int validatedPhoneHeight = 0)
        {
            MajAndroidDisplayResolution.SetExternalOverride(active, validatedPhoneWidth, validatedPhoneHeight);
        }

        /// <inheritdoc/>
        /// <remarks>Asks Java for the default display's real size, and falls back to Unity's native display size.</remarks>
        public bool TryGetPhoneDisplaySize(out int width, out int height)
        {
            try
            {
                var size = _bridge.PhoneDisplaySize();
                if (size is not null && size.Length == 2 && size[0] > 0 && size[1] > 0)
                {
                    width = size[0];
                    height = size[1];
                    return true;
                }
            }
            catch (Exception e)
            {
                MajDebug.LogWarning(nameof(UnityExternalDisplayHost), "Phone display size unavailable: " + e.Message);
            }
            width = Display.main.systemWidth;
            height = Display.main.systemHeight;
            return width > 0 && height > 0;
        }

        /// <inheritdoc/>
        public void ReportRenderSize(long session, int width, int height)
        {
            _bridge.ReportRenderSize(session, width, height);
        }

        /// <inheritdoc/>
        public void Log(string message)
        {
            MajDebug.LogInfo(nameof(UnityExternalDisplayHost), message);
        }
    }
}
