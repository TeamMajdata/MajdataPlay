#nullable enable
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine;
using Bridge = MajdataPlay.Platform.Android.Runtime.Bindings.Net.Majdata.Majdataplay.Androidcontroller.AndroidControllerBridge;

namespace MajdataPlay.IO
{
    /// <summary>
    /// Connects <see cref="AndroidUsbControllerDevice"/> to the generic Java USB transport through the generated
    /// wrapper of <c>net.majdata.majdataplay.androidcontroller.AndroidControllerBridge</c>.
    /// </summary>
    internal sealed class AndroidUsbBridgeTransport : IAndroidUsbControllerTransport
    {
        /// <inheritdoc/>
        public void SetEnabled(bool enabled, string? candidateRulesJson)
        {
            Bridge.SetEnabled(enabled, candidateRulesJson);
        }

        /// <inheritdoc/>
        public sbyte[]? PollUsb()
        {
            return Bridge.PollUsb();
        }

        /// <inheritdoc/>
        public string? UsbDescriptors(long revision)
        {
            return Bridge.UsbDescriptors(revision);
        }

        /// <inheritdoc/>
        public bool SelectUsb(long revision, long attachment, int action, string planJson)
        {
            return Bridge.SelectUsb(revision, attachment, action, planJson);
        }

        /// <inheritdoc/>
        public bool SubmitUsb(long binding, long handle, long operation, int kind, sbyte[] payload)
        {
            return Bridge.SubmitUsb(binding, handle, operation, kind, payload);
        }

        /// <inheritdoc/>
        public sbyte[]? WaitUsbIo(long binding, long handle, int timeoutMs)
        {
            return Bridge.WaitUsbIo(binding, handle, timeoutMs);
        }

        /// <inheritdoc/>
        public bool FailUsbChannel(long binding, long handle)
        {
            return Bridge.FailUsbChannel(binding, handle);
        }

        /// <inheritdoc/>
        public void PublishDiagnostics(long dashboard, long binding, long touch34, int buttons12, int flags, int status,
                                       long touchUntilMs, long buttonsUntilMs)
        {
            Bridge.PublishDiagnostics(dashboard, binding, touch34, buttons12, flags, status, touchUntilMs, buttonsUntilMs);
        }

        /// <inheritdoc/>
        public void SetTextInputFocused(bool focused)
        {
            Bridge.SetTextInputFocused(focused);
        }

        /// <inheritdoc/>
        public void AttachWorkerThread()
        {
            AndroidJNI.AttachCurrentThread();
        }

        /// <inheritdoc/>
        public void DetachWorkerThread()
        {
            AndroidJNI.DetachCurrentThread();
        }

        /// <summary>
        /// Disables the USB attach alias when an earlier run left it enabled. Only the alias component state is read and,
        /// when needed, written; no controller session starts.
        /// </summary>
        public static void DisableAttachAliasIfEnabled()
        {
            Bridge.DisableAttachAliasIfEnabled();
        }
    }
}
#endif
