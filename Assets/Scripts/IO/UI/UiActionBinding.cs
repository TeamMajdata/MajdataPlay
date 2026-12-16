using System;
using System.Runtime.CompilerServices;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Identifies one control source of a <see cref="UiActionBinding"/>.</summary>
    internal readonly struct UiInputSource
    {
        /// <summary>Initializes a source that refers to a physical or keyboard button.</summary>
        /// <param name="zone">The button zone.</param>
        private UiInputSource(ButtonZone zone)
        {
            Button = zone;
            Sensor = default;
            IsButton = true;
        }

        /// <summary>Initializes a source that refers to a touch sensor.</summary>
        /// <param name="area">The sensor area.</param>
        private UiInputSource(SensorArea area)
        {
            Button = default;
            Sensor = area;
            IsButton = false;
        }

        /// <summary>Gets whether the source is a button rather than a touch sensor.</summary>
        internal bool IsButton { get; }

        /// <summary>Gets the button zone of a button source.</summary>
        internal ButtonZone Button { get; }

        /// <summary>Gets the sensor area of a sensor source.</summary>
        internal SensorArea Sensor { get; }

        /// <summary>Creates a source for a button.</summary>
        /// <param name="zone">The button zone.</param>
        /// <returns>The button source.</returns>
        internal static UiInputSource From(ButtonZone zone)
        {
            return new UiInputSource(zone);
        }

        /// <summary>Creates a source for a touch sensor.</summary>
        /// <param name="area">The sensor area.</param>
        /// <returns>The sensor source.</returns>
        internal static UiInputSource From(SensorArea area)
        {
            return new UiInputSource(area);
        }

        /// <summary>Checks whether this source refers to the same control as another source.</summary>
        /// <param name="other">The source to compare.</param>
        /// <returns>True when both identify the same button or sensor.</returns>
        internal bool Matches(UiInputSource other)
        {
            return IsButton == other.IsButton && (IsButton ? Button == other.Button : Sensor == other.Sensor);
        }

        /// <summary>Converts a button zone into a binding source.</summary>
        /// <param name="zone">The button zone.</param>
        /// <returns>The button source.</returns>
        public static implicit operator UiInputSource(ButtonZone zone)
        {
            return new UiInputSource(zone);
        }

        /// <summary>Converts a sensor area into a binding source.</summary>
        /// <param name="area">The sensor area.</param>
        /// <returns>The sensor source.</returns>
        public static implicit operator UiInputSource(SensorArea area)
        {
            return new UiInputSource(area);
        }

        /// <summary>Reads the published control state of this source.</summary>
        /// <returns>A copy of the source's control state for the current input frame.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal InputControlState GetControlState()
        {
            return IsButton
                ? InputManager.GetButtonState(Button)
                : InputManager.GetSensorState(Sensor);
        }

        /// <summary>Reads the raw status edges of this source, matching the legacy frame queries.</summary>
        /// <param name="isPressed">Receives whether the source is currently on.</param>
        /// <param name="pressedThisFrame">Receives whether the source changed from off to on this frame.</param>
        /// <param name="releasedThisFrame">Receives whether the source changed from on to off this frame.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void GetRawState(out bool isPressed, out bool pressedThisFrame, out bool releasedThisFrame)
        {
            if (IsButton)
            {
                var current = InputManager.GetButtonStatusInThisFrame(Button);
                var previous = InputManager.GetButtonStatusInPreviousFrame(Button);
                isPressed = current == SwitchStatus.On;
                pressedThisFrame = previous == SwitchStatus.Off && current == SwitchStatus.On;
                releasedThisFrame = previous == SwitchStatus.On && current == SwitchStatus.Off;
                return;
            }

            var sensorCurrent = InputManager.GetSensorStatusInThisFrame(Sensor);
            var sensorPrevious = InputManager.GetSensorStatusInPreviousFrame(Sensor);
            isPressed = sensorCurrent == SwitchStatus.On;
            pressedThisFrame = sensorPrevious == SwitchStatus.Off && sensorCurrent == SwitchStatus.On;
            releasedThisFrame = sensorPrevious == SwitchStatus.On && sensorCurrent == SwitchStatus.Off;
        }
    }

    /// <summary>Selects whether a binding samples the published control states or the raw per-frame status edges.</summary>
    internal enum UiActionSampling : byte
    {
        /// <summary>Samples <see cref="InputControlState"/>, including delayed click and release completions.</summary>
        ControlState,
        /// <summary>Samples raw previous/current statuses, matching the legacy <c>Is...ClickedInThisFrame</c> queries.</summary>
        RawState
    }

    /// <summary>Selects how simultaneous sources of one action are merged.</summary>
    internal enum UiActionAggregation : byte
    {
        /// <summary>Presses on the first source and releases only when every source is released; overlap and relay do not retrigger.</summary>
        LatchedAny,
        /// <summary>Every source contributes independent press and release pulses, merged within one frame.</summary>
        PerSource
    }

    /// <summary>
    /// The immutable result of sampling one <see cref="UiActionBinding"/> for a published input frame.
    /// Per-source masks describe the sources that reported each signal in that frame.
    /// </summary>
    internal readonly struct UiActionSnapshot
    {
        /// <summary>Initializes a snapshot.</summary>
        /// <param name="isPressed">Whether the action is held.</param>
        /// <param name="pressedThisFrame">Whether the action was pressed this frame.</param>
        /// <param name="releasedThisFrame">Whether the action was released this frame.</param>
        /// <param name="clickCompletedThisFrame">Whether a delayed click completed this frame.</param>
        /// <param name="releaseCompletedThisFrame">Whether a delayed release completion occurred this frame.</param>
        /// <param name="releaseHeldDuration">The held duration of the released source, or zero.</param>
        /// <param name="heldMask">The per-source held mask.</param>
        /// <param name="pressedMask">The per-source pressed mask.</param>
        /// <param name="releasedMask">The per-source released mask.</param>
        /// <param name="clickCompletedMask">The per-source delayed click completion mask.</param>
        /// <param name="releaseCompletedMask">The per-source delayed release completion mask.</param>
        internal UiActionSnapshot(
            bool isPressed,
            bool pressedThisFrame,
            bool releasedThisFrame,
            bool clickCompletedThisFrame,
            bool releaseCompletedThisFrame,
            float releaseHeldDuration,
            ulong heldMask,
            ulong pressedMask,
            ulong releasedMask,
            ulong clickCompletedMask,
            ulong releaseCompletedMask)
        {
            IsPressed = isPressed;
            PressedThisFrame = pressedThisFrame;
            ReleasedThisFrame = releasedThisFrame;
            ClickCompletedThisFrame = clickCompletedThisFrame;
            ReleaseCompletedThisFrame = releaseCompletedThisFrame;
            ReleaseHeldDuration = releaseHeldDuration;
            HeldMask = heldMask;
            PressedMask = pressedMask;
            ReleasedMask = releasedMask;
            ClickCompletedMask = clickCompletedMask;
            ReleaseCompletedMask = releaseCompletedMask;
        }

        /// <summary>Gets whether any source is held.</summary>
        internal bool IsPressed { get; }

        /// <summary>Gets whether the action reported a press edge for this frame.</summary>
        internal bool PressedThisFrame { get; }

        /// <summary>Gets whether the action reported a release edge for this frame.</summary>
        internal bool ReleasedThisFrame { get; }

        /// <summary>Gets whether a delayed click completed for any source this frame.</summary>
        internal bool ClickCompletedThisFrame { get; }

        /// <summary>Gets whether a delayed release completed for any source this frame.</summary>
        internal bool ReleaseCompletedThisFrame { get; }

        /// <summary>Gets the held duration carried by the first delayed release completion this frame.</summary>
        internal float ReleaseHeldDuration { get; }

        /// <summary>Gets which sources are held.</summary>
        internal ulong HeldMask { get; }

        /// <summary>Gets which sources reported a press edge.</summary>
        internal ulong PressedMask { get; }

        /// <summary>Gets which sources reported a release edge.</summary>
        internal ulong ReleasedMask { get; }

        /// <summary>Gets which sources completed a delayed click.</summary>
        internal ulong ClickCompletedMask { get; }

        /// <summary>Gets which sources completed a delayed release.</summary>
        internal ulong ReleaseCompletedMask { get; }
    }

    /// <summary>
    /// Declares one logical UI action over one or more buttons and touch sensors and samples it once for each published
    /// input frame. The binding keeps its latch and delayed-pulse suppression state, so repeated reads of the same
    /// frame are cheap and side-effect free.
    /// </summary>
    internal sealed class UiActionBinding
    {
        /// <summary>The maximum number of sources representable by the per-source masks.</summary>
        private const int MaxSourceCount = 64;

        /// <summary>The declared sources.</summary>
        private readonly UiInputSource[] _sources;

        /// <summary>Whether control states or raw status edges are sampled.</summary>
        private readonly UiActionSampling _sampling;

        /// <summary>How simultaneous source edges are aggregated.</summary>
        private readonly UiActionAggregation _aggregation;

        /// <summary>The delayed release held durations of the latest sample, indexed by source.</summary>
        private readonly float[] _sourceReleaseHeldDurations;

        /// <summary>The snapshot published for the latest sampled frame.</summary>
        private UiActionSnapshot _snapshot;

        /// <summary>The timeline frame number of the latest sample.</summary>
        private ulong _sampledFrame;

        /// <summary>The input generation of the latest sample.</summary>
        private uint _sampledGeneration;

        /// <summary>Whether a sample has been taken for the current frame.</summary>
        private bool _hasSample;

        /// <summary>The aggregate held state observed by the previous sample.</summary>
        private bool _latchedWasPressed;

        /// <summary>Sources that have reported a press since the binding was cancelled or created.</summary>
        private ulong _freshPressMask;

        /// <summary>Sources whose held state started before the last cancellation and must release before acting.</summary>
        private ulong _staleHeldMask;

        /// <summary>The press version of each source when it was cancelled while held.</summary>
        private readonly uint[] _cancelPressVersions;

        /// <summary>Declares an action over the given sources.</summary>
        /// <param name="sampling">Which input representation is sampled.</param>
        /// <param name="aggregation">How simultaneous source edges are merged.</param>
        /// <param name="sources">The buttons and touch sensors that trigger the action.</param>
        /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="sources"/> is empty.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="sources"/> exceeds 64 entries.</exception>
        internal UiActionBinding(UiActionSampling sampling, UiActionAggregation aggregation, params UiInputSource[] sources)
        {
            if (sources is null)
            {
                throw new ArgumentNullException(nameof(sources));
            }
            if (sources.Length == 0)
            {
                throw new ArgumentException("An action binding needs at least one source.", nameof(sources));
            }
            if (sources.Length > MaxSourceCount)
            {
                throw new ArgumentOutOfRangeException(nameof(sources), "An action binding supports at most 64 sources.");
            }

            _sources = (UiInputSource[])sources.Clone();
            _sampling = sampling;
            _aggregation = aggregation;
            _sourceReleaseHeldDurations = new float[sources.Length];
            _cancelPressVersions = new uint[sources.Length];
        }

        /// <summary>Declares a binding over every physical game button in enum order.</summary>
        /// <param name="sampling">Which input representation is sampled.</param>
        /// <param name="aggregation">How simultaneous source edges are merged.</param>
        /// <returns>The binding whose source indexes match <see cref="ButtonZone"/> values.</returns>
        internal static UiActionBinding AllButtons(UiActionSampling sampling, UiActionAggregation aggregation)
        {
            var sources = new UiInputSource[12];
            for (var i = 0; i < sources.Length; i++)
            {
                sources[i] = UiInputSource.From((ButtonZone)i);
            }
            return new UiActionBinding(sampling, aggregation, sources);
        }

        /// <summary>Declares a binding over every logical touch sensor in enum order.</summary>
        /// <param name="sampling">Which input representation is sampled.</param>
        /// <param name="aggregation">How simultaneous source edges are merged.</param>
        /// <returns>The binding whose source indexes match <see cref="SensorArea"/> values.</returns>
        internal static UiActionBinding AllSensors(UiActionSampling sampling, UiActionAggregation aggregation)
        {
            var sources = new UiInputSource[33];
            for (var i = 0; i < sources.Length; i++)
            {
                sources[i] = UiInputSource.From((SensorArea)i);
            }
            return new UiActionBinding(sampling, aggregation, sources);
        }

        /// <summary>Gets the number of declared sources.</summary>
        internal int SourceCount => _sources.Length;

        /// <summary>Samples the binding for a published input frame, returning the cached result for repeated reads.</summary>
        /// <param name="frame">The published input frame to sample.</param>
        /// <returns>The action snapshot for the frame, or an empty snapshot for an unpublished frame.</returns>
        internal UiActionSnapshot Sample(in UiInputFrame frame)
        {
            if (!frame.IsValid)
            {
                return default;
            }
            if (_hasSample && _sampledFrame == frame.Frame && _sampledGeneration == frame.Generation)
            {
                return _snapshot;
            }

            if (!_hasSample || _sampledGeneration != frame.Generation)
            {
                _latchedWasPressed = false;
                _freshPressMask = 0;
                _staleHeldMask = 0;
                Array.Clear(_cancelPressVersions, 0, _cancelPressVersions.Length);
                _hasSample = false;
                _snapshot = default;
            }

            var heldMask = 0UL;
            var pressedMask = 0UL;
            var releasedMask = 0UL;
            var clickCompletedMask = 0UL;
            var releaseCompletedMask = 0UL;
            var releaseHeldDuration = 0f;
            var hasReleaseCompletion = false;
            var sourceCount = _sources.Length;
            for (var i = 0; i < sourceCount; i++)
            {
                var bit = 1UL << i;
                var held = false;
                var pressed = false;
                var released = false;
                var clickCompleted = false;
                var releaseCompleted = false;
                var sourceReleaseHeldDuration = 0f;
                var isStale = (_staleHeldMask & bit) != 0;
                _sourceReleaseHeldDurations[i] = 0f;

                if (_sampling == UiActionSampling.ControlState)
                {
                    var state = _sources[i].GetControlState();
                    if (isStale)
                    {
                        if (!state.IsPressed)
                        {
                            // The old hold ended; its release is not a new action.
                            _staleHeldMask &= ~bit;
                            _freshPressMask &= ~bit;
                            continue;
                        }
                        if (state.PressVersion == _cancelPressVersions[i])
                        {
                            // The old hold remains suppressed until its physical release.
                            continue;
                        }

                        // A new press happened after the cancelled hold without an observed release frame.
                        _staleHeldMask &= ~bit;
                        _freshPressMask &= ~bit;
                        pressed = true;
                    }
                    held = state.IsPressed;
                    pressed |= state.PressedThisFrame;
                    released = state.ReleasedThisFrame;
                    if (pressed)
                    {
                        _freshPressMask |= bit;
                    }
                    var ownerPressVersion = state.PressVersion;
                    var isFresh = (_freshPressMask & bit) != 0;
                    // Delayed pulses are owned by the press that started them. A later press or a
                    // cancellation cannot release the previous press's click or release pulse.
                    clickCompleted = isFresh && ownerPressVersion != 0u &&
                        state.ClickCompletedThisFrame && state.ClickCompletedPressVersion == ownerPressVersion;
                    releaseCompleted = isFresh && ownerPressVersion != 0u &&
                        state.ReleaseCompletedThisFrame && state.ReleaseCompletedPressVersion == ownerPressVersion;
                    if (releaseCompleted)
                    {
                        sourceReleaseHeldDuration = state.ReleaseHeldDuration;
                    }
                }
                else
                {
                    _sources[i].GetRawState(out held, out pressed, out released);
                    if (isStale)
                    {
                        if (!held)
                        {
                            _staleHeldMask &= ~bit;
                            _freshPressMask &= ~bit;
                        }
                        continue;
                    }
                }

                if (held)
                {
                    heldMask |= bit;
                }
                if (pressed)
                {
                    pressedMask |= bit;
                }
                if (released)
                {
                    releasedMask |= bit;
                }
                if (clickCompleted)
                {
                    clickCompletedMask |= bit;
                }
                if (releaseCompleted)
                {
                    releaseCompletedMask |= bit;
                    if (!hasReleaseCompletion)
                    {
                        hasReleaseCompletion = true;
                        releaseHeldDuration = sourceReleaseHeldDuration;
                    }
                }
                _sourceReleaseHeldDurations[i] = sourceReleaseHeldDuration;
            }

            var anyPressed = heldMask != 0;
            bool pressedThisFrame;
            bool releasedThisFrame;
            if (_aggregation == UiActionAggregation.PerSource)
            {
                pressedThisFrame = pressedMask != 0;
                releasedThisFrame = releasedMask != 0;
                _latchedWasPressed = anyPressed;
            }
            else
            {
                var wasPressed = _hasSample
                    ? _latchedWasPressed
                    : (heldMask & ~pressedMask) != 0;
                pressedThisFrame = !wasPressed && anyPressed;
                releasedThisFrame = wasPressed && !anyPressed;
                _latchedWasPressed = anyPressed;
            }

            _hasSample = true;
            _sampledFrame = frame.Frame;
            _sampledGeneration = frame.Generation;
            _snapshot = new UiActionSnapshot(
                anyPressed,
                pressedThisFrame,
                releasedThisFrame,
                clickCompletedMask != 0,
                releaseCompletedMask != 0,
                releaseHeldDuration,
                heldMask,
                pressedMask,
                releasedMask,
                clickCompletedMask,
                releaseCompletedMask);
            return _snapshot;
        }

        /// <summary>Gets the held duration of the source that completed a delayed release in the latest sample.</summary>
        /// <param name="sourceIndex">The zero-based source index.</param>
        /// <returns>The held duration in seconds, or zero when the source did not complete.</returns>
        internal float GetSourceReleaseHeldDuration(int sourceIndex)
        {
            if (sourceIndex < 0 || sourceIndex >= _sourceReleaseHeldDurations.Length)
            {
                return 0f;
            }
            return _sourceReleaseHeldDurations[sourceIndex];
        }

        /// <summary>Gets the held duration of a named source that completed a delayed release in the latest sample.</summary>
        /// <param name="source">The button or sensor source.</param>
        /// <returns>The held duration in seconds, or zero when the source is absent or did not complete.</returns>
        internal float GetSourceReleaseHeldDuration(UiInputSource source)
        {
            return GetSourceReleaseHeldDuration(IndexOf(source));
        }

        /// <summary>Checks whether a named source is held in the supplied snapshot.</summary>
        /// <param name="snapshot">The snapshot sampled from this binding.</param>
        /// <param name="source">The named button or sensor source.</param>
        /// <returns>True when the source is held.</returns>
        internal bool IsHeld(in UiActionSnapshot snapshot, UiInputSource source)
        {
            return HasSource(snapshot.HeldMask, IndexOf(source));
        }

        /// <summary>Checks whether a named source was pressed in the supplied snapshot.</summary>
        /// <param name="snapshot">The snapshot sampled from this binding.</param>
        /// <param name="source">The named button or sensor source.</param>
        /// <returns>True when the source has a press edge.</returns>
        internal bool WasPressed(in UiActionSnapshot snapshot, UiInputSource source)
        {
            return HasSource(snapshot.PressedMask, IndexOf(source));
        }

        /// <summary>Checks whether a named source was released in the supplied snapshot.</summary>
        /// <param name="snapshot">The snapshot sampled from this binding.</param>
        /// <param name="source">The named button or sensor source.</param>
        /// <returns>True when the source has a release edge.</returns>
        internal bool WasReleased(in UiActionSnapshot snapshot, UiInputSource source)
        {
            return HasSource(snapshot.ReleasedMask, IndexOf(source));
        }

        /// <summary>Checks whether a named source completed a delayed click in the supplied snapshot.</summary>
        /// <param name="snapshot">The snapshot sampled from this binding.</param>
        /// <param name="source">The named button or sensor source.</param>
        /// <returns>True when the source completed a click.</returns>
        internal bool WasClickCompleted(in UiActionSnapshot snapshot, UiInputSource source)
        {
            return HasSource(snapshot.ClickCompletedMask, IndexOf(source));
        }

        /// <summary>Checks whether a named source completed a delayed release in the supplied snapshot.</summary>
        /// <param name="snapshot">The snapshot sampled from this binding.</param>
        /// <param name="source">The named button or sensor source.</param>
        /// <returns>True when the source completed a release.</returns>
        internal bool WasReleaseCompleted(in UiActionSnapshot snapshot, UiInputSource source)
        {
            return HasSource(snapshot.ReleaseCompletedMask, IndexOf(source));
        }

        /// <summary>
        /// Cancels pending edges and delayed pulses. Controls held at cancellation stay suppressed until they release,
        /// while a new press that occurs after cancellation is reported normally.
        /// </summary>
        internal void Cancel()
        {
            _hasSample = false;
            _snapshot = default;
            _latchedWasPressed = false;
            _freshPressMask = 0;
            _staleHeldMask = 0;
            Array.Clear(_sourceReleaseHeldDurations, 0, _sourceReleaseHeldDurations.Length);
            Array.Clear(_cancelPressVersions, 0, _cancelPressVersions.Length);
            for (var i = 0; i < _sources.Length; i++)
            {
                var bit = 1UL << i;
                if (_sampling == UiActionSampling.ControlState)
                {
                    var state = _sources[i].GetControlState();
                    if (state.IsPressed)
                    {
                        _staleHeldMask |= bit;
                        _cancelPressVersions[i] = state.PressVersion;
                    }
                }
                else
                {
                    _sources[i].GetRawState(out var held, out _, out _);
                    if (held)
                    {
                        _staleHeldMask |= bit;
                    }
                }
            }
        }

        /// <summary>Finds the zero-based index of a named source in this binding.</summary>
        /// <param name="source">The button or sensor source.</param>
        /// <returns>The source index, or -1 when the source is not part of the binding.</returns>
        private int IndexOf(UiInputSource source)
        {
            for (var i = 0; i < _sources.Length; i++)
            {
                if (_sources[i].Matches(source))
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>Tests whether a per-source mask contains the given source.</summary>
        /// <param name="mask">The mask reported by a snapshot.</param>
        /// <param name="sourceIndex">The zero-based source index.</param>
        /// <returns>Whether the bit is set.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool HasSource(ulong mask, int sourceIndex)
        {
            if ((uint)sourceIndex >= 64u)
            {
                return false;
            }
            return (mask & (1UL << sourceIndex)) != 0;
        }
    }
}
