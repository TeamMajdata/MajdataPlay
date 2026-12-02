#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>The kinds of <c>submitUsb</c> operations.</summary>
    internal enum AndroidUsbSubmitKind
    {
        /// <summary>Writes the payload to the channel's output.</summary>
        Write = 1,
        /// <summary>Opens a new handle of an optional output channel; its opened record announces the handle.</summary>
        Open = 2,
        /// <summary>
        /// Renews the latest frame of a channel whose frames expire, without writing it; the payload is the game's 64-bit
        /// little-endian renewal time in Java's monotonic milliseconds.
        /// </summary>
        Renew = 3,
        /// <summary>
        /// Declares that the managed worker of an acknowledged channel received every reply it waited for on the
        /// handle, so Java's terminal steps need not fence the reply of its latest command; the operation names that
        /// latest command, so a stale declaration never settles a newer one, and the payload is empty.
        /// </summary>
        Settled = 4,
        /// <summary>
        /// Writes a latest frame that expires by the game's renewal time: the payload is that 64-bit little-endian time
        /// in Java's monotonic milliseconds, then the frame, so a frame that was old when it was submitted stays lit only
        /// for the rest of its lifetime.
        /// </summary>
        Frame = 5,
        /// <summary>
        /// Writes an acknowledged command whose reply is known: the payload is the reply length as one byte, the exact
        /// expected reply, then the command. Only that reply, or the settlement of this command, completes it before
        /// Java's terminal steps.
        /// </summary>
        Command = 6,
    }



    /// <summary>
    /// The generic Java USB byte transport of <c>AndroidControllerBridge</c>, as seen by
    /// <see cref="AndroidUsbControllerDevice"/>. The player implementation calls the generated wrapper; tests supply a
    /// fake. Java knows no controller: it enumerates the candidates Unity's rules accept, publishes descriptor
    /// snapshots, executes the plans Unity selects, and moves bytes. Members are called on the Unity main thread
    /// unless their documentation names the managed output worker.
    /// </summary>
    internal interface IAndroidUsbControllerTransport
    {
        /// <summary>Starts or stops the Java session, its USB receiver and the USB attach shortcut.</summary>
        /// <param name="enabled">Whether the session runs.</param>
        /// <param name="candidateRulesJson">The candidate rules of every registered profile, installed before the session starts; null keeps the installed rules.</param>
        void SetEnabled(bool enabled, string? candidateRulesJson);

        /// <summary>Drains everything queued since the previous call without blocking.</summary>
        /// <returns>The batch in the <see cref="AndroidUsbBatchCodec"/> format, an empty array while the feature is off, or null.</returns>
        sbyte[]? PollUsb();

        /// <summary>Returns the descriptor snapshot of a catalogue revision.</summary>
        /// <param name="revision">The revision of a batch header.</param>
        /// <returns>The snapshot JSON, or null once the revision is superseded.</returns>
        string? UsbDescriptors(long revision);

        /// <summary>Returns Unity's selection for a catalogue revision.</summary>
        /// <param name="revision">The revision selected from.</param>
        /// <param name="attachment">The attachment token of the selected device, or zero.</param>
        /// <param name="action">The <see cref="AndroidUsbSelectionAction"/>.</param>
        /// <param name="planJson">The open plan of an <see cref="AndroidUsbSelectionAction.Open"/>, otherwise the status JSON.</param>
        /// <returns>True when Java accepted it for the current revision.</returns>
        bool SelectUsb(long revision, long attachment, int action, string planJson);

        /// <summary>Submits one output operation; never blocks on a device. Also called by the managed output worker.</summary>
        /// <param name="binding">The binding generation the payload was encoded for.</param>
        /// <param name="handle">The handle of the channel.</param>
        /// <param name="operation">The operation number reported with the result.</param>
        /// <param name="kind">The <see cref="AndroidUsbSubmitKind"/>.</param>
        /// <param name="payload">The payload, an empty array for <see cref="AndroidUsbSubmitKind.Open"/>.</param>
        /// <returns>True when accepted.</returns>
        bool SubmitUsb(long binding, long handle, long operation, int kind, sbyte[] payload);

        /// <summary>Waits for the I/O records of an acknowledged channel. Called by the managed output worker only.</summary>
        /// <param name="binding">The binding generation.</param>
        /// <param name="handle">Any handle of the channel.</param>
        /// <param name="timeoutMs">The longest wait in milliseconds; zero does not wait.</param>
        /// <returns>The records in the <see cref="AndroidUsbBatchCodec"/> format, or null when the binding or channel is gone.</returns>
        sbyte[]? WaitUsbIo(long binding, long handle, int timeoutMs);

        /// <summary>Fails a channel handle Unity found broken. Also called by the managed output worker.</summary>
        /// <param name="binding">The binding generation.</param>
        /// <param name="handle">The handle.</param>
        /// <returns>True when the handle was current.</returns>
        bool FailUsbChannel(long binding, long handle);

        /// <summary>Publishes the normalized diagnostics of the live external dashboard.</summary>
        /// <param name="dashboard">The dashboard token of the batch.</param>
        /// <param name="binding">The binding generation.</param>
        /// <param name="touch34">The held physical touch sensors, bits 0 to 33.</param>
        /// <param name="buttons12">The held buttons by managed slot, bits 0 to 11.</param>
        /// <param name="flags">1 touch live, 2 buttons live, 4 input gated, 8 lights connected.</param>
        /// <param name="status">The controller status code.</param>
        /// <param name="touchUntilMs">The Java uptime until which the touch state is valid.</param>
        /// <param name="buttonsUntilMs">The Java uptime until which the button state is valid.</param>
        void PublishDiagnostics(long dashboard, long binding, long touch34, int buttons12, int flags, int status,
                                long touchUntilMs, long buttonsUntilMs);

        /// <summary>Tells Java whether a Unity text field has focus, so controller keyboard keys keep reaching it.</summary>
        /// <param name="focused">Whether a text field has focus.</param>
        void SetTextInputFocused(bool focused);

        /// <summary>Attaches the calling managed output worker thread to the JVM before its first call.</summary>
        void AttachWorkerThread();

        /// <summary>Detaches the calling managed output worker thread from the JVM after its last call.</summary>
        void DetachWorkerThread();
    }
}
