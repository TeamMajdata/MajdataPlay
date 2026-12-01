#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>
    /// The Java side of the Android USB controller session, as seen by <see cref="AndroidUsbControllerDevice"/>.
    /// The player implementation calls the generated wrapper of <c>AndroidControllerBridge</c>; tests supply a fake.
    /// Every member is called on the Unity main thread.
    /// </summary>
    internal interface IAndroidUsbControllerTransport
    {
        /// <summary>Starts or stops the Java controller session, its USB receiver and the USB attach shortcut.</summary>
        /// <param name="enabled">Whether the session runs.</param>
        void SetEnabled(bool enabled);

        /// <summary>Reads and consumes one input frame of a profile decoded in Java.</summary>
        /// <returns>The frame described by <see cref="AndroidController.AndroidControllerFrame"/>, or null.</returns>
        long[]? PollInput();

        /// <summary>Reads and consumes the raw HID input reports received since the previous call.</summary>
        /// <returns>The batch: one flags byte, then records of one length byte and that many report bytes; or null.</returns>
        sbyte[]? PollHidReports();

        /// <summary>Sends one encoded HID output report.</summary>
        /// <param name="report">The report; byte 0 is the report-ID slot.</param>
        /// <returns>True when the report was queued for the bound controller.</returns>
        bool SubmitHidOutput(sbyte[] report);

        /// <summary>Submits one lighting frame of a profile whose lighting protocol runs in Java.</summary>
        /// <param name="rgb">Eight packed <c>0xRRGGBB</c> ring colors followed by the cabinet light.</param>
        void SubmitLights(int[] rgb);

        /// <summary>Returns the controller status code.</summary>
        /// <returns>The status of the bound or awaited controller.</returns>
        int ControllerStatus();

        /// <summary>Returns the identifier of the bound controller profile.</summary>
        /// <returns>The identifier, such as <c>oniimai</c> or <c>maimoller</c>, or an empty string.</returns>
        string ControllerProfile();

        /// <summary>Returns whether the lighting channel of the bound controller is open and has not failed.</summary>
        /// <returns>True while lights can be delivered.</returns>
        bool LightsConnected();

        /// <summary>Tells Java whether a Unity text field has focus, so controller keyboard keys keep reaching it.</summary>
        /// <param name="focused">Whether a text field has focus.</param>
        void SetTextInputFocused(bool focused);
    }
}
