#nullable enable
#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using Bridge = MajdataPlay.Platform.Android.Runtime.Bindings.Net.Majdata.Majdataplay.Androidcontroller.AndroidControllerBridge;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Connects the external display and dashboard owners to the Java controller session through the generated wrapper of
    /// <c>net.majdata.majdataplay.androidcontroller.AndroidControllerBridge</c>.
    /// </summary>
    internal sealed class AndroidDashboardBridge : IAndroidDashboardBridge
    {
        /// <inheritdoc/>
        public void SetExternalDisplay(bool output, int rotationDegrees, int frameRate, int availability)
        {
            Bridge.SetExternalDisplay(output, rotationDegrees, frameRate, availability);
        }

        /// <inheritdoc/>
        public long DisplaySession()
        {
            return Bridge.DisplaySession();
        }

        /// <inheritdoc/>
        public long DisplayPending()
        {
            return Bridge.DisplayPending();
        }

        /// <inheritdoc/>
        public void AuthorizeExternalDisplay(long candidate)
        {
            Bridge.AuthorizeExternalDisplay(candidate);
        }

        /// <inheritdoc/>
        public long DisplayEpoch()
        {
            return Bridge.DisplayEpoch();
        }

        /// <inheritdoc/>
        public void ReportRenderSize(long session, int width, int height)
        {
            Bridge.ReportRenderSize(session, width, height);
        }

        /// <inheritdoc/>
        public int[]? PhoneDisplaySize()
        {
            return Bridge.PhoneDisplaySize();
        }

        /// <inheritdoc/>
        public void SetStats(string statsJson)
        {
            Bridge.SetStats(statsJson);
        }

        /// <inheritdoc/>
        public bool SetArtwork(int kind, byte[] png)
        {
            // The generated binding maps Java byte[] to sbyte[]; artwork changes rarely, so one copy is acceptable.
            var bytes = new sbyte[png.Length];
            Buffer.BlockCopy(png, 0, bytes, 0, png.Length);
            return Bridge.SetArtwork(kind, bytes);
        }

        /// <inheritdoc/>
        public void SetDashboardText(string languageTag, string catalogJson)
        {
            Bridge.SetDashboardText(languageTag, catalogJson);
        }

        /// <inheritdoc/>
        public void SetDashboardLayout(string? layoutJson)
        {
            Bridge.SetDashboardLayout(layoutJson);
        }

        /// <inheritdoc/>
        public string? TakeDashboardLayoutChange()
        {
            return Bridge.TakeDashboardLayoutChange();
        }
    }
}
#endif
