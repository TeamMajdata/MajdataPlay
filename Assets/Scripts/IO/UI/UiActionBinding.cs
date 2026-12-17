using System;
using System.Runtime.CompilerServices;

#nullable enable
namespace MajdataPlay.IO
{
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

        /// <summary>The last sampled publication, also used for generation and latch transitions.</summary>
        private UiInputFrame _sampledFrame;

        /// <summary>Whether a previous sample exists even if its backing buffer has expired.</summary>
        private bool _hasSample;

        /// <summary>Click windows owned by this binding, cleared when it loses focus.</summary>
        private readonly UiClickDelay[] _clickDelays;

        /// <summary>The aggregate held state observed by the previous sample.</summary>
        private bool _latchedWasPressed;

        /// <summary>Physical sources acquired by this binding in the latest publication.</summary>
        private ulong _claimed;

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
            _clickDelays = new UiClickDelay[sources.Length];
        }

        /// <summary>Declares a binding over every physical game button in enum order.</summary>
        /// <param name="sampling">Which input representation is sampled.</param>
        /// <param name="aggregation">How simultaneous source edges are merged.</param>
        /// <returns>The binding whose source indexes match <see cref="ButtonZone"/> values.</returns>
        internal static UiActionBinding AllButtons(UiActionSampling sampling, UiActionAggregation aggregation)
        {
            var sources = new UiInputSource[UiInputSource.ButtonCount];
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
            var sources = new UiInputSource[UiInputSource.SensorCount];
            for (var i = 0; i < sources.Length; i++)
            {
                sources[i] = UiInputSource.From((SensorArea)i);
            }
            return new UiActionBinding(sampling, aggregation, sources);
        }

        /// <summary>Converts a local snapshot mask to physical identities shared by all bindings.</summary>
        /// <param name="localMask">Bits in binding declaration order.</param>
        /// <returns>The corresponding global button and touch bits.</returns>
        internal ulong GetPhysicalMask(ulong localMask)
        {
            var mask = 0UL;
            for (var i = 0; i < _sources.Length && localMask != 0; i++, localMask >>= 1)
            {
                if ((localMask & 1UL) != 0)
                {
                    mask |= _sources[i].Bit;
                }
            }
            return mask;
        }

        /// <summary>Acquires available signals and drops pending pulses owned by a different binding.</summary>
        /// <param name="signals">The matching local signal mask.</param>
        /// <param name="consumed">Physical sources already claimed in this dispatch.</param>
        /// <returns>Previously unclaimed physical sources contributing to this trigger.</returns>
        internal ulong Claim(ulong signals, ulong consumed)
        {
            var unavailable = consumed & ~_claimed;
            if (unavailable != 0)
            {
                for (var i = 0; i < _sources.Length; i++)
                {
                    if ((unavailable & _sources[i].Bit) != 0)
                    {
                        _clickDelays[i] = default;
                        _freshPressMask &= ~(1UL << i);
                    }
                }
            }

            var available = GetPhysicalMask(signals) & ~consumed;
            _claimed |= available;
            return available;
        }

        /// <summary>Gets the number of declared sources.</summary>
        internal int SourceCount => _sources.Length;

        /// <summary>Observes the owner's sample without advancing the action or arming any delayed pulse.</summary>
        /// <param name="frame">The publication the observer is rendering.</param>
        /// <param name="snapshot">Receives the cached action, or an idle snapshot when the owner skipped this frame.</param>
        /// <returns>True if the owner sampled the binding and has not cancelled it.</returns>
        internal bool TryGetSnapshot(in UiInputFrame frame, out UiActionSnapshot snapshot)
        {
            if (_hasSample && _sampledFrame.Matches(frame))
            {
                snapshot = _snapshot;
                return true;
            }
            snapshot = default;
            return false;
        }

        /// <summary>Samples the binding for a published input frame, returning the cached result for repeated reads.</summary>
        /// <param name="frame">The published input frame to sample.</param>
        /// <returns>The action snapshot for the frame, or an empty snapshot for an unpublished frame.</returns>
        internal UiActionSnapshot Sample(in UiInputFrame frame)
        {
            if (!frame.IsValid)
            {
                return default;
            }
            if (_sampledFrame.Matches(frame))
            {
                // Cancellation retires the whole publication, including its release edge.
                return _snapshot;
            }

            if (_sampledFrame.Generation != 0 && _sampledFrame.Generation != frame.Generation)
            {
                _latchedWasPressed = false;
                _freshPressMask = 0;
                _staleHeldMask = 0;
                Array.Clear(_cancelPressVersions, 0, _cancelPressVersions.Length);
                Array.Clear(_clickDelays, 0, _clickDelays.Length);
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
                    var state = frame.GetState(_sources[i]);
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
                    // A late press must neither steal the first click nor revive a cancelled one.
                    // Keep an independent window so a new focus can accept a press while the
                    // physical control is still completing an earlier interaction.
                    clickCompleted = _clickDelays[i].Advance(
                        state.Elapsed,
                        pressed ? ownerPressVersion : 0u,
                        state.ClickCompletedPressVersion) != 0;
                    releaseCompleted = isFresh && ownerPressVersion != 0u &&
                        state.ReleaseCompletedThisFrame && state.ReleaseCompletedPressVersion == ownerPressVersion;
                    if (releaseCompleted)
                    {
                        sourceReleaseHeldDuration = state.ReleaseHeldDuration;
                    }
                }
                else
                {
                    frame.GetRawState(_sources[i], out held, out pressed, out released);
                    if (isStale)
                    {
                        if (held && frame.GetState(_sources[i]).PressVersion == _cancelPressVersions[i])
                        {
                            continue;
                        }
                        _staleHeldMask &= ~bit;
                        if (!held)
                        {
                            continue;
                        }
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
            _sampledFrame = frame;
            _claimed = 0;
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
            Cancel(InputManager.CurrentUiFrame);
        }

        /// <summary>Cancels the binding at the specified publication, including controls not yet sampled.</summary>
        /// <param name="frame">The frame owning the contacts to suppress.</param>
        internal void Cancel(in UiInputFrame frame)
        {
            _sampledFrame = frame;
            _claimed = 0;
            _hasSample = false;
            _snapshot = default;
            _latchedWasPressed = false;
            _freshPressMask = 0;
            _staleHeldMask = 0;
            Array.Clear(_clickDelays, 0, _clickDelays.Length);
            Array.Clear(_sourceReleaseHeldDurations, 0, _sourceReleaseHeldDurations.Length);
            Array.Clear(_cancelPressVersions, 0, _cancelPressVersions.Length);
            for (var i = 0; i < _sources.Length; i++)
            {
                var bit = 1UL << i;
                if (_sampling == UiActionSampling.ControlState)
                {
                    var state = frame.GetState(_sources[i]);
                    if (state.IsPressed)
                    {
                        _staleHeldMask |= bit;
                        _cancelPressVersions[i] = state.PressVersion;
                    }
                }
                else
                {
                    frame.GetRawState(_sources[i], out var held, out _, out _);
                    if (held)
                    {
                        _staleHeldMask |= bit;
                        _cancelPressVersions[i] = frame.GetState(_sources[i]).PressVersion;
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
