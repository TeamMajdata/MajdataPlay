#nullable enable
using System;
using MajdataPlay.IO.AndroidController;
using UnityEngine;

namespace MajdataPlay.IO
{
    /// <summary>Receives the output operations a driver produces; the Android implementation calls <c>submitUsb</c>.</summary>
    internal interface IAndroidUsbOutputSink
    {
        /// <summary>Submits the latest payload of a latest-frame output channel.</summary>
        /// <param name="slot">The managed channel slot.</param>
        /// <param name="handle">The handle incarnation the payload was encoded for.</param>
        /// <param name="payload">The payload, such as a descriptor-sized HID output report with its report-ID slot.</param>
        /// <returns>True when Java accepted the payload for that handle; write completion is reported separately.</returns>
        bool Submit(int slot, long handle, ReadOnlySpan<byte> payload);

        /// <summary>
        /// Submits the latest payload of a latest-frame output channel whose frames expire, with the game's renewal
        /// time of the frame, so Java keeps it lit only until the channel's frame lifetime after that renewal, also
        /// when the frame was already old when it was submitted.
        /// </summary>
        /// <param name="slot">The managed channel slot.</param>
        /// <param name="handle">The handle incarnation the payload was encoded for.</param>
        /// <param name="payload">The payload.</param>
        /// <param name="renewedAtMs">The game's renewal time of the frame in Java's monotonic milliseconds.</param>
        /// <returns>True when Java accepted the payload for that handle; write completion is reported separately.</returns>
        bool SubmitFrame(int slot, long handle, ReadOnlySpan<byte> payload, long renewedAtMs);

        /// <summary>
        /// Renews the shown latest frame of a channel whose frames expire, without writing it, so Java keeps it lit
        /// until the channel's frame lifetime after the game's renewal and darkens it on its own when Unity stalls.
        /// </summary>
        /// <param name="slot">The managed channel slot.</param>
        /// <param name="handle">The handle incarnation the frame was written to.</param>
        /// <param name="renewedAtMs">The game's renewal time in Java's monotonic milliseconds, such as a batch cutoff.</param>
        /// <returns>True when Java renewed the frame.</returns>
        bool Renew(int slot, long handle, long renewedAtMs);
    }

    /// <summary>A side-effect-free view of a driver's input for the dashboard diagnostics.</summary>
    internal readonly struct AndroidUsbDriverDiagnostics
    {
        /// <summary>Creates a view whose held state stays valid until the publisher's own deadline.</summary>
        /// <param name="touch">The held physical touch sensors, bits 0 to 33.</param>
        /// <param name="buttons">The held buttons by managed slot, bits 0 to 11.</param>
        /// <param name="gated">Whether input waits for a neutral report or a stale source is gated.</param>
        /// <param name="touchLive">Whether a touch source is live.</param>
        /// <param name="buttonsLive">Whether a button source is live.</param>
        internal AndroidUsbDriverDiagnostics(long touch, int buttons, bool gated, bool touchLive, bool buttonsLive)
            : this(touch, buttons, gated, touchLive, buttonsLive, -1, -1)
        {
        }

        /// <summary>Creates a view.</summary>
        /// <param name="touch">The held physical touch sensors, bits 0 to 33.</param>
        /// <param name="buttons">The held buttons by managed slot, bits 0 to 11.</param>
        /// <param name="gated">Whether input waits for a neutral report or a stale source is gated.</param>
        /// <param name="touchLive">Whether a touch source is live.</param>
        /// <param name="buttonsLive">Whether a button source is live.</param>
        /// <param name="touchUntilMs">The last Java millisecond at which the touch state is valid: its source's capture time plus <see cref="AndroidUsbInputSources.StaleMs"/>, or -1 when it does not expire.</param>
        /// <param name="buttonsUntilMs">The last Java millisecond at which the button state is valid, or -1 when it does not expire.</param>
        internal AndroidUsbDriverDiagnostics(long touch, int buttons, bool gated, bool touchLive, bool buttonsLive,
                                             long touchUntilMs, long buttonsUntilMs)
        {
            Touch = touch;
            Buttons = buttons;
            IsGated = gated;
            IsTouchLive = touchLive;
            IsButtonsLive = buttonsLive;
            TouchUntilMs = touchUntilMs;
            ButtonsUntilMs = buttonsUntilMs;
        }

        /// <summary>Gets the held physical touch sensors, bits 0 to 33.</summary>
        internal long Touch { get; }
        /// <summary>Gets the held buttons by managed slot, bits 0 to 11; slot 9 is P1.</summary>
        internal int Buttons { get; }
        /// <summary>Gets whether input waits for a neutral report or a stale source is gated.</summary>
        internal bool IsGated { get; }
        /// <summary>Gets whether a touch source is live.</summary>
        internal bool IsTouchLive { get; }
        /// <summary>Gets whether a button source is live.</summary>
        internal bool IsButtonsLive { get; }
        /// <summary>Gets the last Java millisecond at which the touch state is valid, or -1 when it does not expire.</summary>
        internal long TouchUntilMs { get; }
        /// <summary>Gets the last Java millisecond at which the button state is valid, or -1 when it does not expire.</summary>
        internal long ButtonsUntilMs { get; }
    }

    /// <summary>
    /// A profile-bound driver for one binding generation. It consumes the ordered records of every channel into an
    /// <see cref="AndroidControllerInputState"/>, keeping a held mask per source, and turns the desired lighting into
    /// output operations. Records of a handle incarnation other than the channel's current one are ignored. All members
    /// run on the Unity main thread.
    /// </summary>
    internal interface IAndroidUsbDriver
    {
        /// <summary>Gets the profile identifier.</summary>
        string ProfileId { get; }
        /// <summary>Gets whether the touch input of the controller is live.</summary>
        bool IsTouchConnected { get; }
        /// <summary>Gets whether the button input of the controller is live.</summary>
        bool IsButtonConnected { get; }

        /// <summary>
        /// Releases every control and source. A driver whose controller may hold controls at connection, such as one
        /// with several required streams, keeps the neutral gate its binding starts with through a bare reset, such as
        /// the one Java sends for a first attachment.
        /// </summary>
        /// <param name="input">The game input.</param>
        /// <param name="awaitNeutral">Whether input stays released until every required source reported a neutral state.</param>
        void Reset(AndroidControllerInputState input, bool awaitNeutral);


        /// <summary>Starts one batch.</summary>
        /// <param name="input">The game input.</param>
        /// <param name="cutoffMs">The monotonic capture cutoff of the batch.</param>
        void BeginBatch(AndroidControllerInputState input, long cutoffMs);

        /// <summary>Consumes one record in batch order.</summary>
        /// <param name="input">The game input.</param>
        /// <param name="record">The record.</param>
        void Consume(AndroidControllerInputState input, in AndroidUsbBatchRecord record);

        /// <summary>Finishes one batch: stale sources expire at the cutoff, then the frame is completed.</summary>
        /// <param name="input">The game input.</param>
        /// <param name="cutoffMs">The monotonic capture cutoff of the batch.</param>
        void EndBatch(AndroidControllerInputState input, long cutoffMs);

        /// <summary>Takes a channel failure the driver detected, such as a malformed report, for <c>failUsbChannel</c>.</summary>
        /// <param name="slot">Receives the channel slot.</param>
        /// <param name="handle">Receives the handle incarnation.</param>
        /// <returns>True when a failure was pending; it is reported once.</returns>
        bool TryTakeChannelFailure(out int slot, out long handle);

        /// <summary>Renews the desired lighting.</summary>
        /// <param name="ringColors">The ring colors, at least eight entries.</param>
        /// <param name="cabinetBrightness">The cabinet light brightness.</param>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        /// <exception cref="ArgumentException"><paramref name="ringColors"/> has fewer than eight entries.</exception>
        void SetLighting(ReadOnlySpan<Color> ringColors, byte cabinetBrightness, long nowMs);

        /// <summary>Submits the latest-frame output operations that are due.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        /// <param name="sink">Receives the operations.</param>
        void FlushOutput(long nowMs, IAndroidUsbOutputSink sink);

        /// <summary>Returns the diagnostic view at a time without expiring or consuming anything.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        /// <returns>The view.</returns>
        AndroidUsbDriverDiagnostics GetDiagnostics(long nowMs);
    }

    /// <summary>
    /// The command channel of one acknowledged output channel, implemented over <c>submitUsb</c> and
    /// <c>failUsbChannel</c> for the managed output worker. Handles are the incarnations Java announces.
    /// </summary>
    internal interface IAndroidUsbCommandChannel
    {
        /// <summary>Claims the handle Java announced last, or asks Java to open a new one.</summary>
        /// <returns>The handle, or zero when none could be opened.</returns>
        long Open();

        /// <summary>Writes one command.</summary>
        /// <param name="handle">The claimed handle.</param>
        /// <param name="payload">The encoded command.</param>
        /// <param name="expectedReply">
        /// The command's exact reply, which alone completes the command before Java's terminal steps, so a valid reply
        /// of another command never does; empty when the reply is not known in full, so only <see cref="Settle"/>
        /// completes it.
        /// </param>
        /// <returns>True when Java accepted the command; its write result arrives as a record.</returns>
        bool Write(long handle, ReadOnlySpan<byte> payload, ReadOnlySpan<byte> expectedReply);

        /// <summary>Retires a handle without terminal steps; its later records are ignored.</summary>
        /// <param name="handle">The handle.</param>
        void Close(long handle);

        /// <summary>
        /// Declares that every reply the session waited for on a handle arrived, so Java's terminal steps need not
        /// fence the reply of its latest command before they claim the replies. The declaration names that latest
        /// command, so it never settles a newer one.
        /// </summary>
        /// <param name="handle">The claimed handle.</param>
        void Settle(long handle);


        /// <summary>
        /// Converts a time in Java's monotonic milliseconds, such as the batch cutoff at which the game renewed its
        /// lighting, to the worker's clock, using the cutoff of the latest <c>waitUsbIo</c> batch.
        /// </summary>
        /// <param name="transportMs">The Java time.</param>
        /// <param name="workerMs">Receives the same instant on the worker's clock.</param>
        /// <returns>False before the first batch, while the relation of both clocks is unknown.</returns>
        bool TryToWorkerTime(long transportMs, out long workerMs);
    }

    /// <summary>
    /// A managed session that owns one acknowledged output channel on the background output worker, such as a lighting
    /// board that acknowledges every command. Only the worker thread calls its members, except the thread-safe
    /// <see cref="IsReady"/> and <see cref="IsFailed"/> snapshots.
    /// </summary>
    internal interface IAndroidUsbAcknowledgedSession
    {
        /// <summary>Gets whether the session delivers output now; safe from any thread.</summary>
        bool IsReady { get; }
        /// <summary>Gets whether the latest connection failed and a reconnection is pending; safe from any thread.</summary>
        bool IsFailed { get; }
        /// <summary>Gets the time at which <see cref="Update"/> has work to do.</summary>
        long NextDueMs { get; }

        /// <summary>Starts the session on the handle Java announced when the channel opened.</summary>
        /// <param name="nowMs">The worker's monotonic time in milliseconds.</param>
        void Start(long nowMs);

        /// <summary>Renews the desired output from its driver and runs the work that is due.</summary>
        /// <param name="nowMs">The worker's monotonic time in milliseconds.</param>
        void Update(long nowMs);

        /// <summary>Feeds reply bytes read from a handle.</summary>
        /// <param name="handle">The handle the bytes were read from.</param>
        /// <param name="bytes">The bytes.</param>
        /// <param name="nowMs">The worker's monotonic time in milliseconds.</param>
        void Received(long handle, ReadOnlySpan<byte> bytes, long nowMs);

        /// <summary>Reports that a handle failed: a write failed, replies were lost, or its reader ended.</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="nowMs">The worker's monotonic time in milliseconds.</param>
        void Failed(long handle, long nowMs);

        /// <summary>Reports that Java closed a handle without a failure, such as for a pause.</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="nowMs">The worker's monotonic time in milliseconds.</param>
        void Closed(long handle, long nowMs);

        /// <summary>Reports that Java opened a new handle, such as after a pause; the session may claim it at once.</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="nowMs">The worker's monotonic time in milliseconds.</param>
        void Opened(long handle, long nowMs);
    }

    /// <summary>Implemented by drivers whose bindings plan acknowledged output channels.</summary>
    internal interface IAndroidUsbAcknowledgedOutputs
    {
        /// <summary>Creates the managed session of an acknowledged output channel.</summary>
        /// <param name="slot">The managed channel slot.</param>
        /// <param name="channel">The command channel.</param>
        /// <returns>The session, or null when the driver does not own that slot.</returns>
        IAndroidUsbAcknowledgedSession? CreateAcknowledgedSession(int slot, IAndroidUsbCommandChannel channel);
    }

    /// <summary>Applies one drained batch to the driver of its binding generation.</summary>
    internal static class AndroidUsbBatchDispatcher
    {
        /// <summary>
        /// Applies a batch: a reset flag, or closed gameplay ingress, releases every control first and may await a
        /// neutral state; then every record is consumed in order and the frame is finished at the batch cutoff. The
        /// final batch of an ended binding (<see cref="AndroidUsbBatchFlags.Unbound"/>) then releases every held control
        /// while its presses still count. A batch of another binding generation is not applied, so a quarter-second
        /// status poll can never select the wrong codec; the caller then releases input and rebinds.
        /// </summary>
        /// <param name="driver">The driver of the expected binding.</param>
        /// <param name="bindingGeneration">The binding generation the driver was created for.</param>
        /// <param name="input">The game input.</param>
        /// <param name="batch">The batch.</param>
        /// <param name="header">Receives the header when it could be read.</param>
        /// <returns>True when applied; false for a malformed batch or another binding generation.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="driver"/> or <paramref name="input"/> is null.</exception>
        internal static bool Apply(IAndroidUsbDriver driver, long bindingGeneration, AndroidControllerInputState input,
                                   ReadOnlySpan<byte> batch, out AndroidUsbBatchHeader header)
        {
            if (driver is null)
            {
                throw new ArgumentNullException(nameof(driver));
            }
            if (input is null)
            {
                throw new ArgumentNullException(nameof(input));
            }
            if (!AndroidUsbBatchCodec.TryReadHeader(batch, out header) || header.BindingGeneration != bindingGeneration)
            {
                return false;
            }
            var flags = header.Flags;
            // A driver may keep its pending neutral gate through a bare reset, see IAndroidUsbDriver.Reset.

            var awaitNeutral = (flags & AndroidUsbBatchFlags.AwaitNeutral) != 0;
            if ((flags & AndroidUsbBatchFlags.InputOpen) == 0)
            {
                // Without gameplay ingress nothing stays held, and focus return waits for a neutral state.
                driver.Reset(input, true);
            }
            else if ((flags & AndroidUsbBatchFlags.Reset) != 0 || awaitNeutral)
            {
                driver.Reset(input, awaitNeutral);
            }
            driver.BeginBatch(input, header.CutoffMs);
            var offset = AndroidUsbBatchCodec.FirstRecordOffset(batch);
            for (var i = 0; i < header.RecordCount; i++)
            {
                if (!AndroidUsbBatchCodec.TryReadRecord(batch, ref offset, out var record))
                {
                    // A truncated batch leaves the held state unknown.
                    driver.Reset(input, false);
                    return false;
                }
                driver.Consume(input, record);
            }
            driver.EndBatch(input, header.CutoffMs);
            if ((flags & AndroidUsbBatchFlags.Unbound) != 0)
            {
                // The binding ended after these records: their presses still count, nothing stays held.
                input.ReleaseHeld();
            }
            return true;
        }
    }
}
