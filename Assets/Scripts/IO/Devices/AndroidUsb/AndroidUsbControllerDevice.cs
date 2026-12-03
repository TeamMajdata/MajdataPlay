#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.AndroidController;
using UnityEngine;

namespace MajdataPlay.IO
{
    /// <summary>
    /// Owns the active Android USB controller session on top of the generic Java USB transport and publishes its
    /// input, lighting and connection state once per game frame. Java knows no controller: this device installs the
    /// candidate rules of the registered profiles, selects a controller from each descriptor catalogue revision,
    /// sends Java the open plan, and drains every channel record with one <c>pollUsb()</c> call per
    /// <see cref="OnPreUpdate"/>. The records are decoded by the active <see cref="IAndroidUsbDriver"/> of the batch's
    /// binding generation, so the three capability views, <see cref="ButtonRing"/>, <see cref="TouchPanel"/> and
    /// <see cref="LedDevice"/>, share that single poll and every latched edge is consumed exactly once. Latest-frame
    /// lighting is submitted from the main thread; acknowledged lighting runs on an enabled-only background worker.
    /// While the feature is off no device, registry, worker or JNI call exists. Session start, input, selection,
    /// lighting and diagnostics each retry on their own backoff, so a failing lighting channel never stops input. A
    /// batch whose binding has no driver of this device, such as a binding Java kept while the session was handed to a
    /// new device instance, is never left stranded: the bound attachment is opened again, and Java replaces the binding
    /// and announces every handle for the new driver. All members run on the Unity main thread; none waits for the
    /// output worker's thread.
    /// </summary>
    internal sealed class AndroidUsbControllerDevice : IGameDevice, IDisposable
    {
        /// <summary>The Java status code of a connected controller.</summary>
        internal const int StatusConnected = 6;
        /// <summary>The Java status code of a connected controller waiting for every control to be released.</summary>
        internal const int StatusReleaseInputs = 9;
        /// <summary>The Java status code of a connected controller whose lighting channel failed.</summary>
        internal const int StatusLedError = 11;
        /// <summary>The interval at which the desired lighting is renewed for the drivers, in seconds.</summary>
        internal const float LightingRenewalInterval = .4f;
        /// <summary>The delay before a latest-frame output that Java rejected is submitted again, in seconds.</summary>
        internal const float LightingRejectedRetryDelay = .25f;
        /// <summary>How long published dashboard diagnostics stay valid in Java, in milliseconds.</summary>
        internal const long DiagnosticsValidityMs = 1000;
        /// <summary>The interval at which unchanged dashboard diagnostics are published again, in milliseconds.</summary>
        internal const long DiagnosticsRefreshMs = 500;
        /// <summary>The number of ring lights the game writes.</summary>
        internal const int RingLightCount = 8;
        /// <summary>The diagnostics flag of a live touch source.</summary>
        internal const int DiagnosticsTouchFlag = 1;
        /// <summary>The diagnostics flag of a live button source.</summary>
        internal const int DiagnosticsButtonsFlag = 2;
        /// <summary>The diagnostics flag of input gated until every control is released.</summary>
        internal const int DiagnosticsGatedFlag = 4;
        /// <summary>The diagnostics flag of connected lights.</summary>
        internal const int DiagnosticsLightsFlag = 8;

        /// <summary>The first retry delay of a failed call group, in seconds.</summary>
        private const float FirstRetryDelay = 1f;
        /// <summary>The longest retry delay of a failed call group, in seconds.</summary>
        private const float MaxRetryDelay = 30f;
        /// <summary>The number of managed channel slots.</summary>
        private const int SlotCount = 256;
        /// <summary>The most sent plans kept for attributing a late binding generation.</summary>
        private const int SentPlanHistory = 8;

        /// <summary>
        /// The last plan ID given to a sent plan. Plan IDs are unique within the process, so no device instance ever
        /// claims a binding generation that a plan of another instance created.
        /// </summary>
        private static long s_lastPlanId;

        /// <summary>The Java transport.</summary>
        private readonly IAndroidUsbControllerTransport _transport;
        /// <summary>Returns the current unscaled time in seconds.</summary>
        private readonly Func<float> _clock;
        /// <summary>Returns whether a Unity text field has focus.</summary>
        private readonly Func<bool> _textFocus;
        /// <summary>Returns the profile registry; called once, when the session starts.</summary>
        private readonly Func<AndroidUsbProfileRegistry> _registryFactory;
        /// <summary>Returns the output worker's monotonic time in milliseconds, or null for a stopwatch.</summary>
        private readonly Func<long>? _workerClockMs;
        /// <summary>Whether acknowledged output runs on its own thread; tests pump it instead.</summary>
        private readonly bool _threadedOutput;
        /// <summary>The input of the current game frame.</summary>
        private readonly AndroidControllerInputState _input = new();
        /// <summary>The backoff of starting the Java session.</summary>
        private readonly AndroidControllerRetry _sessionRetry = new(FirstRetryDelay, MaxRetryDelay);
        /// <summary>The backoff of the batch reads.</summary>
        private readonly AndroidControllerRetry _inputRetry = new(FirstRetryDelay, MaxRetryDelay);
        /// <summary>The backoff of the controller selection.</summary>
        private readonly AndroidControllerRetry _selectionRetry = new(FirstRetryDelay, MaxRetryDelay);
        /// <summary>The backoff of the lighting output.</summary>
        private readonly AndroidControllerRetry _lightingRetry = new(FirstRetryDelay, MaxRetryDelay);
        /// <summary>The backoff of the dashboard diagnostics.</summary>
        private readonly AndroidControllerRetry _diagnosticsRetry = new(FirstRetryDelay, MaxRetryDelay);
        /// <summary>The latest ring colors written by the game.</summary>
        private readonly Color[] _ledColors = new Color[RingLightCount];
        /// <summary>The handle of each slot of the binding, or zero.</summary>
        private readonly long[] _slotHandles = new long[SlotCount];
        /// <summary>The newest handle Java reported for each slot of the binding, opened, closed or failed, or zero.</summary>
        private readonly long[] _slotNewest = new long[SlotCount];
        /// <summary>Whether the latest output write of each latest-frame slot failed.</summary>
        private readonly bool[] _slotOutputFailed = new bool[SlotCount];
        /// <summary>The latest-frame output sink of the main thread.</summary>
        private readonly OutputSink _sink;
        /// <summary>The profile registry, created when the session starts.</summary>
        private AndroidUsbProfileRegistry? _registry;
        /// <summary>The driver of the current binding generation, or null.</summary>
        private IAndroidUsbDriver? _driver;
        /// <summary>The plan of the current binding generation, or null.</summary>
        private AndroidUsbOpenPlan? _plan;
        /// <summary>The acknowledged output worker of the current binding, or null.</summary>
        private AndroidUsbAcknowledgedWorker? _worker;
        /// <summary>
        /// The open plans sent to Java whose binding generation has not arrived, oldest first, at most
        /// <see cref="SentPlanHistory"/>. Java names the plan ID of every generation it opens, so a plan Java applied
        /// late, also one already given up as dropped, still gets its own driver, never the driver of a newer plan.
        /// </summary>
        private readonly List<SentPlan> _sentPlans = new();
        /// <summary>
        /// The newest sent plan that may still bind, or null once it bound or Java dropped it. While it waits, no other
        /// plan is sent, also across the transient generation zero between an unbind and Java's next binding.
        /// </summary>
        private SentPlan? _pending;
        /// <summary>The user's controller choices that the next selection applies.</summary>
        private AndroidUsbControllerPreferences _preferences = AndroidUsbControllerPreferences.Default;
        /// <summary>The preferences the plan of <see cref="_driver"/> was created with.</summary>
        private AndroidUsbControllerPreferences _boundPreferences = AndroidUsbControllerPreferences.Default;
        /// <summary>The binding generation of <see cref="_driver"/>, or zero.</summary>
        private long _bindingGeneration;
        /// <summary>The plan ID of the plan of <see cref="_driver"/>, or zero.</summary>
        private long _boundPlanId;
        /// <summary>The catalogue revision last selected from.</summary>
        private long _selectedRevision;
        /// <summary>The latest cabinet brightness written by the game.</summary>
        private byte _cabinetBrightness = byte.MaxValue;
        /// <summary>Whether the game wrote lighting at least once.</summary>
        private bool _hasLighting;
        /// <summary>Whether the game changed the lighting since the drivers were renewed.</summary>
        private bool _lightingChanged;
        /// <summary>The time from which the desired lighting is renewed again.</summary>
        private float _nextLightingRenewal;
        /// <summary>The text-field focus last reported to Java.</summary>
        private bool _textFocused;
        /// <summary>Whether <see cref="_textFocused"/> was reported at least once.</summary>
        private bool _textFocusReported;
        /// <summary>The dashboard token of the last published diagnostics, or zero.</summary>
        private long _publishedToken;
        /// <summary>The binding of the last published diagnostics.</summary>
        private long _publishedBinding;
        /// <summary>The touch state of the last published diagnostics.</summary>
        private long _publishedTouch;
        /// <summary>The buttons of the last published diagnostics.</summary>
        private int _publishedButtons;
        /// <summary>The flags of the last published diagnostics.</summary>
        private int _publishedFlags;
        /// <summary>The status of the last published diagnostics.</summary>
        private int _publishedStatus;
        /// <summary>The touch capture deadline of the last published diagnostics, or -1 when the source does not expire.</summary>
        private long _publishedTouchUntil;
        /// <summary>The button capture deadline of the last published diagnostics, or -1 when the source does not expire.</summary>
        private long _publishedButtonsUntil;
        /// <summary>The Java time from which unchanged diagnostics are published again.</summary>
        private long _diagnosticsRefreshAt;
        /// <summary>Whether the Java session runs.</summary>
        private bool _sessionStarted;
        /// <summary>Whether <see cref="Dispose"/> ran.</summary>
        private bool _disposed;

        /// <summary>Creates the device; the Java session starts at the first <see cref="OnPreUpdate"/>.</summary>
        /// <param name="transport">The Java transport.</param>
        /// <param name="clock">Returns the current unscaled time in seconds; null selects <see cref="Time.unscaledTime"/>.</param>
        /// <param name="textFocus">Returns whether a Unity text field has focus; null selects <see cref="InputManager.SuppressKeyboardGameButtons"/>.</param>
        /// <param name="registry">Returns the profile registry when the session starts; null selects <see cref="AndroidUsbProfileRegistry.Shared"/>.</param>
        /// <param name="workerClockMs">Returns the output worker's monotonic time in milliseconds; null selects a stopwatch.</param>
        /// <param name="threadedOutput">Whether acknowledged output runs on its own thread; false lets tests pump it.</param>
        /// <exception cref="ArgumentNullException"><paramref name="transport"/> is null.</exception>
        public AndroidUsbControllerDevice(IAndroidUsbControllerTransport transport, Func<float>? clock = null,
                                          Func<bool>? textFocus = null, Func<AndroidUsbProfileRegistry>? registry = null,
                                          Func<long>? workerClockMs = null, bool threadedOutput = true)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _clock = clock ?? (() => Time.unscaledTime);
            _textFocus = textFocus ?? (() => InputManager.SuppressKeyboardGameButtons);
            _registryFactory = registry ?? (() => AndroidUsbProfileRegistry.Shared);
            _workerClockMs = workerClockMs;
            _threadedOutput = threadedOutput;
            _sink = new OutputSink(this);
            ButtonRing = new AndroidUsbButtonRingDevice(this);
            TouchPanel = new AndroidUsbTouchPanelDevice(this);
            LedDevice = new AndroidUsbLedDevice(this);
        }

        /// <summary>Gets the button ring view of the controller.</summary>
        public AndroidUsbButtonRingDevice ButtonRing { get; }
        /// <summary>Gets the touch panel view of the controller.</summary>
        public AndroidUsbTouchPanelDevice TouchPanel { get; }
        /// <summary>Gets the lighting view of the controller.</summary>
        public AndroidUsbLedDevice LedDevice { get; }
        /// <summary>Gets whether the controller reports a live touch stream.</summary>
        public bool IsTouchConnected { get; private set; }
        /// <summary>Gets whether the controller reports a live button stream.</summary>
        public bool IsButtonConnected { get; private set; }
        /// <summary>
        /// Gets whether the controller's ring lighting is connected: the output the plan declares as its ring lighting
        /// is ready, which for an acknowledged channel is its session and for a latest-frame output an open handle whose
        /// last write has not failed. A plan whose declared ring output is absent, or that declares none, is never
        /// connected, whatever other outputs are open.
        /// </summary>
        public bool IsLedConnected { get; private set; }
        /// <summary>Gets whether any input or lighting channel of the controller is connected.</summary>
        public bool IsConnected => IsTouchConnected || IsButtonConnected || IsLedConnected;
        /// <summary>
        /// Gets whether the input of the current game frame holds the final presses of a binding Java already ended, such
        /// as by an unplug: the controller reports disconnected, yet those presses count once, in this frame only.
        /// </summary>
        public bool HoldsFinalPresses { get; private set; }
        /// <summary>Gets the input of the current game frame.</summary>
        internal AndroidControllerInputState Input => _input;
        /// <summary>Gets the driver of the current binding generation, or null.</summary>
        internal IAndroidUsbDriver? Driver => _driver;
        /// <summary>Gets the binding generation of the current driver, or zero.</summary>
        internal long BindingGeneration => _bindingGeneration;
        /// <summary>Gets the plan ID of the current driver's plan, as Java reported it, or zero.</summary>
        internal long BoundPlanId => _boundPlanId;
        /// <summary>Gets the acknowledged output worker of the current binding, or null.</summary>
        internal AndroidUsbAcknowledgedWorker? AcknowledgedWorker => _worker;
        /// <summary>Gets the controller status of the latest batch, refined by the driver's gate and lamp health.</summary>
        internal int Status { get; private set; }
        /// <summary>Gets the user's controller choices that selection applies.</summary>
        internal AndroidUsbControllerPreferences Preferences => _preferences;

        /// <summary>
        /// Applies the user's controller choices. A change selects again at the next <see cref="OnPreUpdate"/>, also
        /// from the catalogue revision already seen: a bound controller whose plan the choices change is opened again
        /// with the new plan, and one they no longer accept is released, so Java runs its close steps and blacks its
        /// lights out. Either way the next driver waits for every control to be released. Unchanged choices do nothing.
        /// </summary>
        /// <param name="preferredProfileId">The only profile to use, or null to use every registered profile.</param>
        /// <param name="inputMode">The button source of controllers that offer several.</param>
        internal void Configure(string? preferredProfileId, AndroidUsbInputMode inputMode)
        {
            var preferences = new AndroidUsbControllerPreferences(preferredProfileId, inputMode);
            if (preferences.Equals(_preferences))
            {
                return;
            }
            _preferences = preferences;
            _selectedRevision = 0;
            MajDebug.LogInfo(nameof(AndroidUsbControllerDevice), $"Controller preferences changed to {preferences}");
        }

        /// <summary>
        /// Starts the Java session when needed, then drains the batch once: selects a controller when the catalogue
        /// changed, applies the records to the driver of the batch's binding, flushes the lighting and publishes the
        /// dashboard diagnostics. Does nothing after <see cref="Dispose"/>.
        /// </summary>
        public void OnPreUpdate()
        {
            if (_disposed)
            {
                return;
            }
            HoldsFinalPresses = false;
            var now = _clock();
            if (!StartSession(now) || !_inputRetry.IsReady(now))
            {
                ReleaseInput();
                return;
            }
            try
            {
                ReportTextFocus();
                ApplyBatch(_transport.PollUsb(), now);
                Succeed(_inputRetry, "Input");
            }
            catch (Exception e)
            {
                ReleaseInput();
                Fail(_inputRetry, "Input", now, e);
            }
        }

        /// <summary>Buffers the ring colors and the cabinet brightness for the next lighting renewal.</summary>
        /// <param name="colors">The ring colors, at least eight entries.</param>
        /// <param name="cabinetBrightness">The cabinet light brightness.</param>
        /// <exception cref="ArgumentException"><paramref name="colors"/> has fewer than eight entries.</exception>
        public void WriteLeds(ReadOnlySpan<Color> colors, byte cabinetBrightness)
        {
            if (colors.Length < _ledColors.Length)
            {
                throw new ArgumentException("Eight ring colors are required.", nameof(colors));
            }
            if (!_hasLighting || _cabinetBrightness != cabinetBrightness)
            {
                _cabinetBrightness = cabinetBrightness;
                _lightingChanged = true;
            }
            for (var i = 0; i < _ledColors.Length; i++)
            {
                if (_ledColors[i] != colors[i])
                {
                    _ledColors[i] = colors[i];
                    _lightingChanged = true;
                }
            }
            _hasLighting = true;
        }

        /// <summary>
        /// Releases every control, stops the output worker and stops the Java session, which runs the prearmed terminal
        /// steps of every lit output before it releases the handles.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            ReleaseInput();
            IsLedConnected = false;
            StopWorker();
            if (!_sessionStarted)
            {
                return;
            }
            try
            {
                _transport.SetEnabled(false, null);
                MajDebug.LogInfo(nameof(AndroidUsbControllerDevice), "Android USB controller session stopped");
            }
            catch (Exception e)
            {
                MajDebug.LogError(nameof(AndroidUsbControllerDevice), "Stopping the controller session failed: " + e.Message);
            }
            _sessionStarted = false;
        }

        /// <summary>Starts the Java session with the candidate rules of every registered profile, on its own backoff.</summary>
        /// <param name="now">The current time in seconds.</param>
        /// <returns>True while the session runs.</returns>
        private bool StartSession(float now)
        {
            if (_sessionStarted)
            {
                return true;
            }
            if (!_sessionRetry.IsReady(now))
            {
                return false;
            }
            try
            {
                _registry ??= _registryFactory();
                _transport.SetEnabled(true, _registry.CandidateRulesJson);
                _sessionStarted = true;
                _sessionRetry.Succeed();
                MajDebug.LogInfo(nameof(AndroidUsbControllerDevice),
                    $"Android USB controller session started with {_registry.Profiles.Count} profiles");
                return true;
            }
            catch (Exception e)
            {
                Fail(_sessionRetry, "Session", now, e);
                return false;
            }
        }

        /// <summary>Applies one drained batch.</summary>
        /// <param name="raw">The batch, or null.</param>
        /// <param name="now">The current time in seconds.</param>
        private void ApplyBatch(sbyte[]? raw, float now)
        {
            var batch = raw is null ? ReadOnlySpan<byte>.Empty : MemoryMarshal.Cast<sbyte, byte>(raw.AsSpan());
            if (!AndroidUsbBatchCodec.TryReadHeader(batch, out var header))
            {
                ReleaseInput();
                return;
            }
            Select(header, now);
            if (header.BindingGeneration != _bindingGeneration)
            {
                Bind(header);
            }
            var driver = _driver;
            if (driver is null)
            {
                ReleaseInput();
                Status = header.TransportStatus;
                PublishDiagnostics(header, now);
                return;
            }
            if (!AndroidUsbBatchDispatcher.Apply(driver, _bindingGeneration, _input, batch, out _))
            {
                _input.Release();
            }
            if ((header.Flags & AndroidUsbBatchFlags.Unbound) != 0)
            {
                // The final batch of a binding Java already ended, such as by an unplug: its presses count in this
                // frame and nothing stays held. The ended binding takes no output, and the next batch, which names no
                // binding or another one, drops its driver.
                IsTouchConnected = false;
                IsButtonConnected = false;
                IsLedConnected = false;
                HoldsFinalPresses = true;
                Status = header.TransportStatus;
                return;
            }
            Track(batch, header);
            RecoverWorker();
            if (driver.TryTakeChannelFailure(out _, out var failedHandle))
            {
                _transport.FailUsbChannel(_bindingGeneration, failedHandle);
            }
            IsTouchConnected = driver.IsTouchConnected;
            IsButtonConnected = driver.IsButtonConnected;
            IsLedConnected = LightsConnected();
            FlushLighting(driver, header.CutoffMs, now);
            Status = ComputeStatus(header.TransportStatus, driver.GetDiagnostics(header.CutoffMs).IsGated);
            PublishDiagnostics(header, now);
        }

        /// <summary>
        /// Selects a controller from a new catalogue revision and returns the action to Java: open the selected device
        /// with its plan, ask for its permission, or report why nothing opens. A device already bound stays bound.
        /// </summary>
        /// <param name="header">The batch header.</param>
        /// <param name="now">The current time in seconds.</param>
        private void Select(in AndroidUsbBatchHeader header, float now)
        {
            if (header.CatalogueRevision == 0 || header.CatalogueRevision == _selectedRevision || !_selectionRetry.IsReady(now))
            {
                return;
            }
            try
            {
                var revision = header.CatalogueRevision;
                if (!ResolvePendingPlan(header))
                {
                    _selectedRevision = revision;
                    Succeed(_selectionRetry, "Selection");
                    return;
                }
                var json = _transport.UsbDescriptors(revision);
                if (!AndroidUsbDescriptorSnapshot.TryParse(json, out var snapshot) || snapshot is null)
                {
                    // A superseded revision returns null; the next batch carries the newer one.
                    _selectedRevision = revision;
                    if (json is not null)
                    {
                        MajDebug.LogWarning(nameof(AndroidUsbControllerDevice), $"Malformed descriptor snapshot {revision}");
                    }
                    return;
                }
                var registry = _registry ??= _registryFactory();
                var preferences = _preferences;
                var selection = registry.Select(snapshot.Devices, header.Attachment, snapshot.PendingPermission,
                    preferences);
                var attachment = selection.Device?.Attachment ?? 0;
                var opens = selection.Action == AndroidUsbSelectionAction.Open && selection.Binding is not null;
                // A driver planned before the user's latest choices is checked against them.
                var outdated = header.BindingGeneration != 0 && _driver is not null
                    && !_boundPreferences.Equals(preferences);
                // So is a binding this device inherited without a driver, such as one a previous device instance opened
                // under other choices: Java only releases the attachment it actually bound.
                var inherited = header.BindingGeneration != 0 && _driver is null && !AwaitsBinding(header);
                if ((outdated || inherited) && (!opens || attachment != header.Attachment))
                {
                    ReleaseRejected(revision, header);
                }
                else if (opens)
                {
                    var bound = header.BindingGeneration != 0 && header.Attachment == attachment;
                    // A binding without a driver of this device, which no pending plan of this device will bind, is
                    // opened again, so this device never waits for records Java announced before it existed.
                    var stranded = bound && _driver is null && !AwaitsBinding(header);
                    if (!bound || stranded || (outdated && !AwaitsReplan(attachment, preferences)))
                    {
                        var plan = selection.Binding!.CreateOpenPlan();
                        var planJson = plan.ToJson();
                        if (outdated && _plan is not null
                            && string.Equals(planJson, _plan.ToJson(), StringComparison.Ordinal))
                        {
                            // The new choices leave the plan, and so the driver, unchanged: nothing reopens.
                            _boundPreferences = preferences;
                        }
                        else if (Send(revision, attachment, selection.Binding!, plan, preferences, header))
                        {
                            MajDebug.LogInfo(nameof(AndroidUsbControllerDevice), stranded
                                ? $"Reopening {selection.Binding.ProfileId} bound as {header.BindingGeneration} without a driver"
                                : outdated
                                    ? $"Reopening {selection.Binding.ProfileId} with the new plan for {preferences}"
                                    : $"Opening {selection.Binding.ProfileId} at {selection.Device!.DevicePath}");
                        }
                    }
                }
                else
                {
                    _transport.SelectUsb(revision, attachment, (int)selection.Action, StatusJson(selection.Status));
                }
                _selectedRevision = revision;
                Succeed(_selectionRetry, "Selection");
            }
            catch (Exception e)
            {
                Fail(_selectionRetry, "Selection", now, e);
            }
        }

        /// <summary>
        /// Sends an open plan to Java under a new plan ID and records it, so the binding generation Java opens for it,
        /// which names the same plan ID, applies exactly this plan and its choices.
        /// </summary>
        /// <param name="revision">The catalogue revision selected from.</param>
        /// <param name="attachment">The attachment token of the device.</param>
        /// <param name="binding">The verified binding the plan was created from.</param>
        /// <param name="plan">The plan.</param>
        /// <param name="preferences">The choices the plan was created with.</param>
        /// <param name="header">The batch header the selection was made for.</param>
        /// <returns>True when Java accepted the plan for the revision.</returns>
        private bool Send(long revision, long attachment, AndroidUsbControllerBinding binding, AndroidUsbOpenPlan plan,
                          AndroidUsbControllerPreferences preferences, in AndroidUsbBatchHeader header)
        {
            var planId = Interlocked.Increment(ref s_lastPlanId);
            if (!_transport.SelectUsb(revision, attachment, (int)AndroidUsbSelectionAction.Open, plan.ToJson(planId)))
            {
                return false;
            }
            var sent = new SentPlan(planId, binding, plan, preferences, header.BindingGeneration, revision);
            if (_sentPlans.Count == SentPlanHistory)
            {
                _sentPlans.RemoveAt(0);
            }
            _sentPlans.Add(sent);
            _pending = sent;
            return true;
        }

        /// <summary>
        /// Settles the pending plan before a selection: Java applies a selection only while its catalogue revision is
        /// the latest and the Activity is resumed, and a resume enumerates again. A plan whose binding has not arrived
        /// therefore either still waits on Java's UI thread, while its revision is the latest, or was dropped, once a
        /// newer revision exists. A waiting plan blocks another one, also while Java transiently reports no binding
        /// between an unbind and its next generation, so Java opens the plans one at a time; a dropped plan no longer
        /// blocks, so the selection sends it again, but it stays recorded, so a late binding of it still gets its own
        /// driver.
        /// </summary>
        /// <param name="header">The batch header.</param>
        /// <returns>False while the pending plan may still bind; true when the selection may proceed.</returns>
        private bool ResolvePendingPlan(in AndroidUsbBatchHeader header)
        {
            var pending = _pending;
            if (pending is null || header.BindingPlanId == pending.PlanId)
            {
                return true;
            }
            if (header.CatalogueRevision == pending.Revision)
            {
                return false;
            }
            MajDebug.LogWarning(nameof(AndroidUsbControllerDevice),
                $"Java did not apply the {pending.Binding.ProfileId} plan {pending.PlanId} of revision "
                + $"{pending.Revision}; selecting again");
            _pending = null;
            return true;
        }

        /// <summary>
        /// Asks Java to release the bound controller because the user's choices no longer accept it, or select another
        /// device: Java closes every channel with its close steps, which black the lights out, and enumerates again, so
        /// the next catalogue revision selects under the new choices. The request names the attachment of the batch
        /// header, which is the one Java bound, also when this device holds no driver for it.
        /// </summary>
        /// <param name="revision">The catalogue revision selected from.</param>
        /// <param name="header">The batch header naming the bound attachment.</param>
        private void ReleaseRejected(long revision, in AndroidUsbBatchHeader header)
        {
            if (_transport.SelectUsb(revision, header.Attachment, (int)AndroidUsbSelectionAction.Unsupported,
                    StatusJson(AndroidUsbSelectionStatus.UnsupportedDevice)))
            {
                MajDebug.LogInfo(nameof(AndroidUsbControllerDevice),
                    $"Releasing {_driver?.ProfileId ?? "the controller"} at attachment {header.Attachment} bound as "
                    + $"{header.BindingGeneration}: {_preferences} no longer selects it");
            }
        }


        /// <summary>Returns whether the pending plan already reopens an attachment for the current choices.</summary>
        /// <param name="attachment">The bound attachment.</param>
        /// <param name="preferences">The current choices.</param>
        /// <returns>True when a plan for the attachment and the choices awaits its binding.</returns>
        private bool AwaitsReplan(long attachment, AndroidUsbControllerPreferences preferences)
        {
            return _pending is not null && _pending.Binding.Device.Attachment == attachment
                && _pending.Preferences.Equals(preferences);
        }

        /// <summary>
        /// Follows the binding generation of a batch: a generation whose plan ID names a plan this device sent creates
        /// that plan's driver, whichever plan was sent after it; any other generation, including none, leaves no
        /// driver. Input is released either way, and the previous output worker is cancelled without waiting for its
        /// thread. A generation of no plan of this device selects again at once, which opens the bound attachment again
        /// for this device, and so does a driver whose plan predates the user's latest choices.
        /// </summary>
        /// <param name="header">The batch header.</param>
        private void Bind(in AndroidUsbBatchHeader header)
        {
            StopWorker();
            _driver = null;
            _plan = null;
            Array.Clear(_slotHandles, 0, _slotHandles.Length);
            Array.Clear(_slotNewest, 0, _slotNewest.Length);
            Array.Clear(_slotOutputFailed, 0, _slotOutputFailed.Length);
            _input.Release();
            _bindingGeneration = header.BindingGeneration;
            _boundPlanId = 0;
            if (header.BindingGeneration == 0)
            {
                // No binding, also the transient one between an unbind and Java's next generation.
                return;
            }
            var index = FindSentPlan(header);
            if (index < 0)
            {
                if (_pending is not null && header.BindingGeneration == _pending.After)
                {
                    // The stranded generation the pending plan replaces: Java's next generation binds it.
                    return;
                }
                // No plan of this device belongs to the generation: select again instead of waiting for a driver.
                _selectedRevision = 0;
                MajDebug.LogWarning(nameof(AndroidUsbControllerDevice),
                    $"Binding {header.BindingGeneration} of plan {header.BindingPlanId} has no driver; selecting "
                    + "again");
                return;
            }
            var sent = _sentPlans[index];
            // Java opens plans in the order they were sent, so no plan sent before this one binds any more.
            _sentPlans.RemoveRange(0, index + 1);
            if (_pending == sent)
            {
                _pending = null;
            }
            _driver = sent.Binding.CreateDriver();
            _plan = sent.Plan;
            _boundPlanId = sent.PlanId;
            _boundPreferences = sent.Preferences;
            if (!_boundPreferences.Equals(_preferences))
            {
                // The user changed the choices while this plan was being opened: check it against them at once.
                _selectedRevision = 0;
            }
            _sink.Reset();
            // A new binding receives the current lights even when the game did not change them.
            _lightingChanged = _hasLighting;
            MajDebug.LogInfo(nameof(AndroidUsbControllerDevice),
                $"Bound {_driver.ProfileId} plan {_boundPlanId} as binding {_bindingGeneration}");
        }

        /// <summary>Returns whether a batch's binding is one Java opened for a plan this device sent.</summary>
        /// <param name="header">The batch header.</param>
        /// <returns>
        /// True when the binding's plan ID names a sent plan of the bound attachment and this device has not bound the
        /// generation yet.
        /// </returns>
        private bool AwaitsBinding(in AndroidUsbBatchHeader header)
        {
            return header.BindingGeneration != 0 && header.BindingGeneration != _bindingGeneration
                && FindSentPlan(header) >= 0;
        }

        /// <summary>Finds the sent plan that created a batch's binding generation.</summary>
        /// <param name="header">The batch header.</param>
        /// <returns>
        /// The index in <see cref="_sentPlans"/> of the plan whose plan ID the header names for its attachment, or -1.
        /// </returns>
        private int FindSentPlan(in AndroidUsbBatchHeader header)
        {
            if (header.BindingPlanId == 0)
            {
                return -1;
            }
            for (var i = 0; i < _sentPlans.Count; i++)
            {
                var sent = _sentPlans[i];
                if (sent.PlanId == header.BindingPlanId && sent.Binding.Device.Attachment == header.Attachment)
                {
                    return i;
                }
            }
            return -1;
        }


        /// <summary>
        /// Follows the lifecycle and output records of a batch: the open and newest handle of each slot, the health of
        /// latest-frame outputs, and the opening of an acknowledged channel, which starts its output worker. An
        /// acknowledged channel whose first open failed starts its worker as well, which reopens it on the session's
        /// backoff.
        /// </summary>
        /// <param name="batch">The batch.</param>
        /// <param name="header">The batch header.</param>
        private void Track(ReadOnlySpan<byte> batch, in AndroidUsbBatchHeader header)
        {
            var offset = AndroidUsbBatchCodec.FirstRecordOffset(batch);
            for (var i = 0; i < header.RecordCount; i++)
            {
                if (!AndroidUsbBatchCodec.TryReadRecord(batch, ref offset, out var record))
                {
                    return;
                }
                switch (record.Kind)
                {
                    case AndroidUsbRecordKind.Opened:
                        _slotHandles[record.Slot] = record.Handle;
                        _slotNewest[record.Slot] = Math.Max(_slotNewest[record.Slot], record.Handle);
                        _slotOutputFailed[record.Slot] = false;
                        StartWorker(record.Slot, record.Handle, true);
                        break;
                    case AndroidUsbRecordKind.Closed:
                    case AndroidUsbRecordKind.Failed:
                        _slotNewest[record.Slot] = Math.Max(_slotNewest[record.Slot], record.Handle);
                        if (_slotHandles[record.Slot] == record.Handle)
                        {
                            _slotHandles[record.Slot] = 0;
                        }
                        if (record.Kind == AndroidUsbRecordKind.Failed)
                        {
                            // A first open that failed has no opened record: its worker owns the retries.
                            StartWorker(record.Slot, record.Handle, false);
                        }
                        break;
                    case AndroidUsbRecordKind.OutputCompleted:
                        if (record.Payload.Length >= 12 && record.Handle == _slotHandles[record.Slot])
                        {
                            var status = BinaryPrimitives.ReadInt32LittleEndian(record.Payload.Slice(8));
                            if (status == 0)
                            {
                                _slotOutputFailed[record.Slot] = false;
                            }
                            else if (status == 1)
                            {
                                _slotOutputFailed[record.Slot] = true;
                            }
                        }
                        break;
                }
            }
        }

        /// <summary>
        /// Starts the output worker of an acknowledged channel when Java opened it or failed to. A running worker
        /// follows the channel's new handles itself; an ended one is replaced, so a new handle is never stranded behind
        /// a worker that left.
        /// </summary>
        /// <param name="slot">The channel slot.</param>
        /// <param name="handle">The handle incarnation Java reported.</param>
        /// <param name="opened">Whether Java opened the handle; false for a closed or failed one, which the worker reopens.</param>
        private void StartWorker(int slot, long handle, bool opened)
        {
            var channel = _plan?.FindChannel(slot);
            if (channel is null || channel.OutputPolicy != AndroidUsbOutputPolicy.Acknowledged
                || _driver is not IAndroidUsbAcknowledgedOutputs outputs)
            {
                return;
            }
            if (_worker is not null)
            {
                if (!_worker.IsEnded)
                {
                    return;
                }
                StopWorker();
            }
            try
            {
                _worker = new AndroidUsbAcknowledgedWorker(_transport, _bindingGeneration, slot, handle, opened, outputs,
                    _workerClockMs, _threadedOutput);
                if (!opened)
                {
                    MajDebug.LogWarning(nameof(AndroidUsbControllerDevice), $"Slot {slot} failed to open; retrying on its backoff");
                }
            }
            catch (Exception e)
            {
                MajDebug.LogError(nameof(AndroidUsbControllerDevice), $"Starting the output worker of slot {slot} failed: {e.Message}");
            }
        }

        /// <summary>
        /// Replaces an output worker that ended while its binding lives, such as one whose address Java retired after
        /// several pause and resume handle changes before the worker saw them: the new worker starts from the newest
        /// handle Java reported for the slot, claiming it when it is open and reopening it otherwise. A worker that
        /// ended at the newest handle is left alone until Java reports another one.
        /// </summary>
        private void RecoverWorker()
        {
            var worker = _worker;
            if (worker is null || !worker.IsEnded)
            {
                return;
            }
            var slot = worker.Slot;
            var newest = _slotNewest[slot];
            if (newest <= worker.Address)
            {
                return;
            }
            MajDebug.LogWarning(nameof(AndroidUsbControllerDevice),
                $"Slot {slot} output worker ended at handle {worker.Address}; restarting it for handle {newest}");
            StartWorker(slot, newest, _slotHandles[slot] == newest);
        }

        /// <summary>Cancels the output worker, if any, without waiting for its thread.</summary>
        private void StopWorker()
        {
            var worker = _worker;
            _worker = null;
            worker?.Dispose();
        }

        /// <summary>Returns whether the ring lighting of the binding is connected.</summary>
        /// <returns>
        /// For the output the plan declares as its ring lighting: the readiness of its acknowledged session, also while
        /// that channel never opened, or the health of its open latest-frame output; false when the declared output is
        /// absent from the plan or none is declared.
        /// </returns>
        private bool LightsConnected()
        {
            var plan = _plan;
            var ring = plan is null || plan.RingLightingSlot < 0 ? null : plan.FindChannel(plan.RingLightingSlot);
            if (ring is null)
            {
                return false;
            }
            switch (ring.OutputPolicy)
            {
                case AndroidUsbOutputPolicy.Acknowledged:
                    return _worker is not null && _worker.Slot == ring.Slot && _worker.IsReady;
                case AndroidUsbOutputPolicy.LatestFrame:
                    return _slotHandles[ring.Slot] != 0 && !_slotOutputFailed[ring.Slot];
                default:
                    return false;
            }
        }

        /// <summary>Returns whether an output channel of the binding failed.</summary>
        /// <returns>True when the acknowledged worker or a latest-frame output reports a failure.</returns>
        private bool LightsFailed()
        {
            if (_worker is not null && _worker.IsFailed)
            {
                return true;
            }
            var plan = _plan;
            if (plan is null)
            {
                return false;
            }
            foreach (var channel in plan.Channels)
            {
                if (channel.OutputPolicy == AndroidUsbOutputPolicy.LatestFrame && _slotOutputFailed[channel.Slot])
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Renews the driver's desired lighting when the game changed it or every
        /// <see cref="LightingRenewalInterval"/>, so a steady color stays fresh, then submits the latest-frame output
        /// that is due, on its own backoff.
        /// </summary>
        /// <param name="driver">The driver.</param>
        /// <param name="nowMs">The batch cutoff in Java's monotonic milliseconds.</param>
        /// <param name="now">The current time in seconds.</param>
        private void FlushLighting(IAndroidUsbDriver driver, long nowMs, float now)
        {
            if (!_lightingRetry.IsReady(now))
            {
                return;
            }
            try
            {
                if (_hasLighting && (_lightingChanged || now >= _nextLightingRenewal))
                {
                    driver.SetLighting(_ledColors, _cabinetBrightness, nowMs);
                    _lightingChanged = false;
                    _nextLightingRenewal = now + LightingRenewalInterval;
                }
                _sink.Begin(now);
                driver.FlushOutput(nowMs, _sink);
                Succeed(_lightingRetry, "Lighting");
            }
            catch (Exception e)
            {
                IsLedConnected = false;
                Fail(_lightingRetry, "Lighting", now, e);
            }
        }

        /// <summary>
        /// Publishes the normalized diagnostics only while Java reports a live external dashboard token: a full
        /// snapshot for a new token or binding, then every change of the held state, gate, connection, status, lamp
        /// health or capture deadline, and again before the previous snapshot's validity ends. An expiring source is
        /// published with its exact deadline, its capture time plus <see cref="AndroidUsbInputSources.StaleMs"/>
        /// inclusive, and again whenever a newer capture moves it, so a later Unity stall never expires the dashboard
        /// before the driver's own deadline; a source that does not expire is valid for
        /// <see cref="DiagnosticsValidityMs"/>.
        /// </summary>
        /// <param name="header">The batch header.</param>
        /// <param name="now">The current time in seconds.</param>
        private void PublishDiagnostics(in AndroidUsbBatchHeader header, float now)
        {
            var token = header.DashboardToken;
            if (token == 0)
            {
                _publishedToken = 0;
                return;
            }
            if (!_diagnosticsRetry.IsReady(now))
            {
                return;
            }
            var cutoff = header.CutoffMs;
            var diagnostics = _driver?.GetDiagnostics(cutoff) ?? default;
            var flags = (diagnostics.IsTouchLive ? DiagnosticsTouchFlag : 0)
                | (diagnostics.IsButtonsLive ? DiagnosticsButtonsFlag : 0)
                | (diagnostics.IsGated ? DiagnosticsGatedFlag : 0)
                | (IsLedConnected ? DiagnosticsLightsFlag : 0);
            var binding = _driver is null ? 0 : _bindingGeneration;
            var touchUntil = diagnostics.TouchUntilMs >= 0 ? diagnostics.TouchUntilMs : cutoff + DiagnosticsValidityMs;
            var buttonsUntil = diagnostics.ButtonsUntilMs >= 0 ? diagnostics.ButtonsUntilMs : cutoff + DiagnosticsValidityMs;
            // A moved capture deadline is a change of its own, also while the held state stays the same.
            var unchanged = token == _publishedToken && binding == _publishedBinding && diagnostics.Touch == _publishedTouch
                && diagnostics.Buttons == _publishedButtons && flags == _publishedFlags && Status == _publishedStatus
                && diagnostics.TouchUntilMs == _publishedTouchUntil && diagnostics.ButtonsUntilMs == _publishedButtonsUntil
                && cutoff < _diagnosticsRefreshAt;
            if (unchanged)
            {
                return;
            }
            try
            {
                _transport.PublishDiagnostics(token, header.BindingGeneration, diagnostics.Touch, diagnostics.Buttons, flags,
                    Status, touchUntil, buttonsUntil);
                _publishedToken = token;
                _publishedBinding = binding;
                _publishedTouch = diagnostics.Touch;
                _publishedButtons = diagnostics.Buttons;
                _publishedFlags = flags;
                _publishedStatus = Status;
                _publishedTouchUntil = diagnostics.TouchUntilMs;
                _publishedButtonsUntil = diagnostics.ButtonsUntilMs;
                _diagnosticsRefreshAt = cutoff + DiagnosticsRefreshMs;
                Succeed(_diagnosticsRetry, "Diagnostics");
            }
            catch (Exception e)
            {
                Fail(_diagnosticsRetry, "Diagnostics", now, e);
            }
        }

        /// <summary>Refines Java's transport status with the driver's neutral gate and the lamp health.</summary>
        /// <param name="transportStatus">The transport status of the batch.</param>
        /// <param name="gated">Whether input waits for a neutral report.</param>
        /// <returns>The status code; release-inputs takes precedence over a lamp error.</returns>
        private int ComputeStatus(int transportStatus, bool gated)
        {
            if (transportStatus != StatusConnected)
            {
                return transportStatus;
            }
            if (gated)
            {
                return StatusReleaseInputs;
            }
            return LightsFailed() ? StatusLedError : StatusConnected;
        }

        /// <summary>Returns the status document of a selection without a plan.</summary>
        /// <param name="status">The selection status.</param>
        /// <returns>The JSON.</returns>
        private static string StatusJson(AndroidUsbSelectionStatus status)
        {
            var builder = new StringBuilder(32);
            builder.Append('{');
            AndroidUsbJson.WriteProperty(builder, "version", AndroidUsbOpenPlan.Version, true);
            AndroidUsbJson.WriteProperty(builder, "status", (int)status);
            builder.Append('}');
            return builder.ToString();
        }

        /// <summary>Tells Java when a Unity text field gains or loses focus; only changes cross JNI.</summary>
        private void ReportTextFocus()
        {
            var focused = _textFocus();
            if (_textFocusReported && focused == _textFocused)
            {
                return;
            }
            _transport.SetTextInputFocused(focused);
            _textFocused = focused;
            _textFocusReported = true;
        }

        /// <summary>Releases every control and reports the input streams as disconnected.</summary>
        private void ReleaseInput()
        {
            _input.Release();
            IsTouchConnected = false;
            IsButtonConnected = false;
            HoldsFinalPresses = false;
        }

        /// <summary>Clears a backoff and logs a recovery.</summary>
        /// <param name="retry">The backoff of the call group.</param>
        /// <param name="name">The call group name.</param>
        private static void Succeed(AndroidControllerRetry retry, string name)
        {
            if (retry.Succeed())
            {
                MajDebug.LogInfo(nameof(AndroidUsbControllerDevice), name + " recovered");
            }
        }

        /// <summary>Records a failed call group and logs its next retry.</summary>
        /// <param name="retry">The backoff of the call group.</param>
        /// <param name="name">The call group name.</param>
        /// <param name="now">The current time in seconds.</param>
        /// <param name="error">The failure.</param>
        private static void Fail(AndroidControllerRetry retry, string name, float now, Exception error)
        {
            var delay = retry.Fail(now);
            MajDebug.LogWarning(nameof(AndroidUsbControllerDevice), $"{name} failed, retry in {delay:0.#}s: {error.Message}");
        }

        /// <summary>One open plan sent to Java under its plan ID, kept until its generation arrives.</summary>
        private sealed class SentPlan
        {
            /// <summary>Creates a sent plan.</summary>
            /// <param name="planId">The plan ID Java reports for the binding generation it opens for the plan.</param>
            /// <param name="binding">The verified binding the plan was created from.</param>
            /// <param name="plan">The plan.</param>
            /// <param name="preferences">The choices the plan was created with.</param>
            /// <param name="after">The binding generation Java reported when the plan was sent.</param>
            /// <param name="revision">The catalogue revision the plan was sent for.</param>
            internal SentPlan(long planId, AndroidUsbControllerBinding binding, AndroidUsbOpenPlan plan,
                              AndroidUsbControllerPreferences preferences, long after, long revision)
            {
                PlanId = planId;
                Binding = binding;
                Plan = plan;
                Preferences = preferences;
                After = after;
                Revision = revision;
            }

            /// <summary>Gets the plan ID Java reports for the binding generation it opens for the plan.</summary>
            internal long PlanId { get; }
            /// <summary>Gets the verified binding the plan was created from, which creates the driver.</summary>
            internal AndroidUsbControllerBinding Binding { get; }
            /// <summary>Gets the plan.</summary>
            internal AndroidUsbOpenPlan Plan { get; }
            /// <summary>Gets the choices the plan was created with.</summary>
            internal AndroidUsbControllerPreferences Preferences { get; }
            /// <summary>
            /// Gets the binding generation Java reported when the plan was sent: a stranded generation the plan
            /// replaces, never one the plan created.
            /// </summary>
            internal long After { get; }
            /// <summary>
            /// Gets the catalogue revision the plan was sent for. Java applies a selection only while that revision is
            /// the latest, so a newer revision without the plan's binding means Java dropped the plan.
            /// </summary>
            internal long Revision { get; }
        }

        /// <summary>
        /// Submits latest-frame outputs to Java from the main thread. A payload Java rejected, for example during its
        /// own pause, is not submitted again before <see cref="LightingRejectedRetryDelay"/>; the reused buffers keep
        /// steady-state output free of allocations.
        /// </summary>
        private sealed class OutputSink : IAndroidUsbOutputSink
        {
            /// <summary>The owning device.</summary>
            private readonly AndroidUsbControllerDevice _owner;
            /// <summary>The reusable payload buffers by length.</summary>
            private readonly sbyte[]?[] _buffers = new sbyte[]?[256];
            /// <summary>The time of the flush in progress.</summary>
            private float _now;
            /// <summary>The time before which no payload is submitted after a rejection.</summary>
            private float _rejectedUntil;
            /// <summary>The reusable payload of a renewal.</summary>
            private readonly sbyte[] _renewal = new sbyte[sizeof(long)];
            /// <summary>The next operation number.</summary>
            private long _operation;

            /// <summary>Creates the sink.</summary>
            /// <param name="owner">The owning device.</param>
            internal OutputSink(AndroidUsbControllerDevice owner)
            {
                _owner = owner;
            }

            /// <summary>Starts a flush.</summary>
            /// <param name="now">The current time in seconds.</param>
            internal void Begin(float now)
            {
                _now = now;
            }

            /// <summary>Forgets a rejection, for a new binding.</summary>
            internal void Reset()
            {
                _rejectedUntil = 0;
            }

            /// <inheritdoc />
            public bool Submit(int slot, long handle, ReadOnlySpan<byte> payload)
            {
                if (_now < _rejectedUntil || handle == 0)
                {
                    return false;
                }
                var buffer = payload.Length < _buffers.Length ? _buffers[payload.Length] : null;
                if (buffer is null)
                {
                    buffer = new sbyte[payload.Length];
                    if (payload.Length < _buffers.Length)
                    {
                        _buffers[payload.Length] = buffer;
                    }
                }
                MemoryMarshal.Cast<byte, sbyte>(payload).CopyTo(buffer);
                var accepted = _owner._transport.SubmitUsb(_owner._bindingGeneration, handle, ++_operation,
                    (int)AndroidUsbSubmitKind.Write, buffer);
                if (!accepted)
                {
                    _rejectedUntil = _now + LightingRejectedRetryDelay;
                }
                return accepted;
            }

            /// <inheritdoc />
            public bool SubmitFrame(int slot, long handle, ReadOnlySpan<byte> payload, long renewedAtMs)
            {
                if (_now < _rejectedUntil || handle == 0)
                {
                    return false;
                }
                var length = sizeof(long) + payload.Length;
                var buffer = length < _buffers.Length ? _buffers[length] : null;
                if (buffer is null)
                {
                    buffer = new sbyte[length];
                    if (length < _buffers.Length)
                    {
                        _buffers[length] = buffer;
                    }
                }
                var bytes = MemoryMarshal.Cast<sbyte, byte>(buffer.AsSpan());
                BinaryPrimitives.WriteInt64LittleEndian(bytes, renewedAtMs);
                payload.CopyTo(bytes.Slice(sizeof(long)));
                var accepted = _owner._transport.SubmitUsb(_owner._bindingGeneration, handle, ++_operation,
                    (int)AndroidUsbSubmitKind.Frame, buffer);
                if (!accepted)
                {
                    _rejectedUntil = _now + LightingRejectedRetryDelay;
                }
                return accepted;
            }

            /// <inheritdoc />
            public bool Renew(int slot, long handle, long renewedAtMs)

            {
                if (handle == 0)
                {
                    return false;
                }
                BinaryPrimitives.WriteInt64LittleEndian(MemoryMarshal.Cast<sbyte, byte>(_renewal.AsSpan()), renewedAtMs);
                return _owner._transport.SubmitUsb(_owner._bindingGeneration, handle, ++_operation,
                    (int)AndroidUsbSubmitKind.Renew, _renewal);
            }

        }
    }
}
