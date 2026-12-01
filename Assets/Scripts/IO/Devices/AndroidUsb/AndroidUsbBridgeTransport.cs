#nullable enable
#if UNITY_ANDROID && !UNITY_EDITOR
using Bridge = MajdataPlay.Platform.Android.Runtime.Bindings.Net.Majdata.Majdataplay.Androidcontroller.AndroidControllerBridge;

namespace MajdataPlay.IO
{
    /// <summary>
    /// Connects <see cref="AndroidUsbControllerDevice"/> to the Java controller session through the generated wrapper of
    /// <c>net.majdata.majdataplay.androidcontroller.AndroidControllerBridge</c>.
    /// </summary>
    internal sealed class AndroidUsbBridgeTransport : IAndroidUsbControllerTransport
    {
        /// <inheritdoc/>
        public void SetEnabled(bool enabled)
        {
            Bridge.SetEnabled(enabled);
        }

        /// <inheritdoc/>
        public long[]? PollInput()
        {
            return Bridge.PollInput();
        }

        /// <inheritdoc/>
        public sbyte[]? PollHidReports()
        {
            return Bridge.PollHidReports();
        }

        /// <inheritdoc/>
        public bool SubmitHidOutput(sbyte[] report)
        {
            return Bridge.SubmitHidOutput(report);
        }

        /// <inheritdoc/>
        public void SubmitLights(int[] rgb)
        {
            Bridge.SubmitLights(rgb);
        }

        /// <inheritdoc/>
        public int ControllerStatus()
        {
            return Bridge.ControllerStatus();
        }

        /// <inheritdoc/>
        public string ControllerProfile()
        {
            return Bridge.ControllerProfile() ?? string.Empty;
        }

        /// <inheritdoc/>
        public bool LightsConnected()
        {
            return Bridge.LightsConnected();
        }

        /// <inheritdoc/>
        public void SetTextInputFocused(bool focused)
        {
            Bridge.SetTextInputFocused(focused);
        }
    }
}
#endif
