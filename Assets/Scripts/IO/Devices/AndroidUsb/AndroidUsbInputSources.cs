#nullable enable
using System;
using MajdataPlay.IO.AndroidController;

namespace MajdataPlay.IO
{
    /// <summary>
    /// Merges the held masks of a controller's input sources, such as a touch stream, a HID button board and owned
    /// keys, into one <see cref="AndroidControllerInputState"/>. Every report updates only its own source and is
    /// observed in order, so a tap between two game frames is kept and one source can never release another. An
    /// expiring source that does not report for more than <see cref="StaleMs"/> is released at the batch cutoff; when it
    /// was held, its reports count as released until it reports neutral once, so a stuck stream that resumes cannot
    /// press a menu. After a reset that awaits neutral, input stays released until the latest decoded report of every
    /// required source was neutral and every source is released: a held source that merely went silent is released by
    /// its expiry but never arms input, because only a fresh neutral report does. An expiring required source's neutral
    /// report arms input only while it is fresh, within <see cref="StaleMs"/> inclusive of the arming time, so a source
    /// that reported neutral once and then went offline never lets another source arm input. The arming time is the
    /// latest capture or cutoff observed across every source, never the capture time of the report being applied, so a
    /// report that arrives out of order with an older capture time, such as a touch report captured long before a
    /// button board report already applied, is judged by how old it is now. Each source keeps the capture time of its
    /// latest report and of its latest neutral report, neither of which moves back for an older report. A source whose
    /// every report is a complete snapshot, such as a touch stream or a button board, ignores a report captured strictly
    /// before the latest report it applied since its latest reset or release: the outdated report changes neither its
    /// held, neutral nor gate state and counts no click, while reports captured in the same millisecond apply in order.
    /// An expiry releases the source but keeps that ordering time, so a neutral report captured before a held report
    /// that expired never opens the gate the expiry closed. A gap in a source's records makes its held state unknown:
    /// the first observation after it seeds the held state without counting any edge, also when it arrives batches
    /// later, and until then the source is released at every batch end.
    /// An authoritative state that replaces lost events, such as the held keys after a key overflow, is applied with
    /// <see cref="Seed"/>, which likewise counts no edge.
    /// </summary>
    internal sealed class AndroidUsbInputSources
    {
        /// <summary>A source that does not report for longer than this is released, in milliseconds.</summary>
        internal const long StaleMs = 500;
        /// <summary>The physical touch sensors a report may hold, bits 0 to 33.</summary>
        internal const long TouchMask = (1L << AndroidControllerFrame.RawTouchCount) - 1;

        /// <summary>The held touch sensors of each source.</summary>
        private readonly long[] _touch;
        /// <summary>The held buttons of each source, by managed slot.</summary>
        private readonly int[] _buttons;
        /// <summary>
        /// The latest capture time among each source's reports, or -1 once it expired; an older report never moves it
        /// back. It times the source's staleness.
        /// </summary>
        private readonly long[] _reportedAt;
        /// <summary>
        /// The latest capture time among the reports each source applied since its latest reset or release, or -1; an
        /// expiry keeps it, so a snapshot captured before it stays outdated after the source went stale.
        /// </summary>
        private readonly long[] _appliedAt;
        /// <summary>
        /// The capture time of the neutral report that made each source's state neutral, valid while
        /// <see cref="_neutral"/>; a neutral report with an older capture time never moves it back.
        /// </summary>
        private readonly long[] _neutralAt;
        /// <summary>Whether each source expired while held and waits for a neutral report.</summary>
        private readonly bool[] _gated;
        /// <summary>
        /// Whether each source's latest decoded report since the latest reset, gap or release held nothing; an expiry
        /// never sets it.
        /// </summary>
        private readonly bool[] _neutral;
        /// <summary>Whether each source lost records and its next observation seeds its held state without edges.</summary>
        private readonly bool[] _resync;
        /// <summary>Whether each source expires.</summary>
        private readonly bool[] _expires;
        /// <summary>Whether each source must report neutral before input arms after a reset that awaits neutral.</summary>
        private readonly bool[] _required;
        /// <summary>Whether each source's reports are complete snapshots, so one captured before the latest is outdated.</summary>
        private readonly bool[] _snapshots;
        /// <summary>The touch states passed to <see cref="AndroidControllerInputState.Observe"/>.</summary>
        private readonly bool[] _touchStates = new bool[AndroidControllerFrame.RawTouchCount];
        /// <summary>The button states passed to <see cref="AndroidControllerInputState.Observe"/>.</summary>
        private readonly bool[] _buttonStates = new bool[AndroidControllerFrame.ButtonStateCount];
        /// <summary>
        /// The latest capture or cutoff time observed across every source since the latest reset, against which arming
        /// checks each neutral report's freshness.
        /// </summary>
        private long _observedMs = long.MinValue;
        /// <summary>Whether input stays released until every required source reported a neutral state.</summary>
        private bool _awaitNeutral;

        /// <summary>Creates released sources that neither expire nor are required.</summary>
        /// <param name="count">The number of sources.</param>
        /// <param name="awaitNeutral">Whether input stays released until every required source reported a neutral state.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is not positive.</exception>
        internal AndroidUsbInputSources(int count, bool awaitNeutral)
        {
            if (count <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "At least one input source is required.");
            }
            _touch = new long[count];
            _buttons = new int[count];
            _reportedAt = new long[count];
            _appliedAt = new long[count];
            _neutralAt = new long[count];
            _gated = new bool[count];
            _neutral = new bool[count];
            _resync = new bool[count];
            _expires = new bool[count];
            _required = new bool[count];
            _snapshots = new bool[count];
            Array.Fill(_reportedAt, -1L);
            Array.Fill(_appliedAt, -1L);
            _awaitNeutral = awaitNeutral;
        }

        /// <summary>Gets whether input stays released until every required source reported a neutral state.</summary>
        internal bool IsAwaitingNeutral => _awaitNeutral;

        /// <summary>Sets the behavior of one source.</summary>
        /// <param name="source">The source index.</param>
        /// <param name="expires">Whether the source is released after <see cref="StaleMs"/> without a report.</param>
        /// <param name="required">Whether the source must report neutral before input arms after a reset that awaits neutral.</param>
        /// <param name="snapshots">
        /// Whether every report of the source is a complete snapshot of its controls at its capture time, so a report
        /// captured strictly before the latest applied one is outdated and ignored; false for a state the caller
        /// accumulates from events in record order, such as owned keys, whose latest report is always the newest state.
        /// </param>
        internal void Configure(int source, bool expires, bool required, bool snapshots)
        {
            _expires[source] = expires;
            _required[source] = required;
            _snapshots[source] = snapshots;
        }

        /// <summary>Releases every control and source.</summary>
        /// <param name="input">The game input.</param>
        /// <param name="awaitNeutral">Whether input stays released until every required source reported a neutral state.</param>
        internal void Reset(AndroidControllerInputState input, bool awaitNeutral)
        {
            Array.Clear(_touch, 0, _touch.Length);
            Array.Clear(_buttons, 0, _buttons.Length);
            Array.Fill(_reportedAt, -1L);
            Array.Fill(_appliedAt, -1L);
            Array.Clear(_gated, 0, _gated.Length);
            Array.Clear(_neutral, 0, _neutral.Length);
            Array.Clear(_resync, 0, _resync.Length);
            _awaitNeutral = awaitNeutral;
            _observedMs = long.MinValue;
            input.Release();
        }

        /// <summary>Starts one batch.</summary>
        /// <param name="input">The game input.</param>
        internal void Begin(AndroidControllerInputState input)
        {
            input.BeginObservations();
        }

        /// <summary>Applies one report of a source; a rising control counts as a click.</summary>
        /// <param name="input">The game input.</param>
        /// <param name="source">The source index.</param>
        /// <param name="touch">The held physical touch sensors, bits 0 to 33.</param>
        /// <param name="buttons">The held buttons by managed slot, bits 0 to 11.</param>
        /// <param name="captureMs">The capture time of the report.</param>
        internal void Report(AndroidControllerInputState input, int source, long touch, int buttons, long captureMs)
        {
            Apply(input, source, touch, buttons, captureMs, false);
        }

        /// <summary>
        /// Applies the authoritative state of a source that replaces lost reports, such as the held keys after a key
        /// overflow: it updates the held state without counting any click, so a control pressed while its events were
        /// lost becomes held without a click, and one released meanwhile is released.
        /// </summary>
        /// <param name="input">The game input.</param>
        /// <param name="source">The source index.</param>
        /// <param name="touch">The held physical touch sensors, bits 0 to 33.</param>
        /// <param name="buttons">The held buttons by managed slot, bits 0 to 11.</param>
        /// <param name="captureMs">The capture time of the state.</param>
        internal void Seed(AndroidControllerInputState input, int source, long touch, int buttons, long captureMs)
        {
            Apply(input, source, touch, buttons, captureMs, true);
        }

        /// <summary>Applies one decoded state of a source.</summary>
        /// <param name="input">The game input.</param>
        /// <param name="source">The source index.</param>
        /// <param name="touch">The held physical touch sensors, bits 0 to 33.</param>
        /// <param name="buttons">The held buttons by managed slot, bits 0 to 11.</param>
        /// <param name="captureMs">The capture time of the state.</param>
        /// <param name="seed">Whether the state seeds the held state without counting clicks.</param>
        private void Apply(AndroidControllerInputState input, int source, long touch, int buttons, long captureMs, bool seed)
        {
            if (_snapshots[source] && _appliedAt[source] >= 0 && captureMs < _appliedAt[source])
            {
                // A snapshot captured before the latest one already applied is outdated, also after that one expired:
                // it must neither overwrite the newer held state, release, open the gate or arm anything, nor create an
                // edge when the newer state returns.
                return;
            }
            touch &= TouchMask;
            buttons &= (1 << AndroidControllerFrame.ButtonStateCount) - 1;
            // Only a decoded report that holds nothing counts as a fresh neutral observation; a gated report that is
            // masked to released below does not.
            var neutral = touch == 0 && buttons == 0;
            if (_gated[source])
            {
                if (neutral)
                {
                    _gated[source] = false;
                }
                else
                {
                    touch = 0;
                    buttons = 0;
                }
            }
            _touch[source] = touch;
            _buttons[source] = buttons;
            _reportedAt[source] = Math.Max(_reportedAt[source], captureMs);
            _appliedAt[source] = Math.Max(_appliedAt[source], captureMs);
            if (neutral)
            {
                // A neutral report keeps the capture time of a newer neutral report it arrived after.
                _neutralAt[source] = _neutral[source] ? Math.Max(_neutralAt[source], captureMs) : captureMs;
            }
            _neutral[source] = neutral;
            _observedMs = Math.Max(_observedMs, captureMs);
            // The first observation after lost records may show a control pressed during the gap or long before it:
            // it seeds the held state, never a click.
            seed |= _resync[source];
            _resync[source] = false;
            // Arming judges every neutral report against the latest time observed across the sources, also when this
            // report arrived out of order with an older capture time.
            Changed(input, !seed, _observedMs);
        }

        /// <summary>Releases one source, for example when its channel closed or failed.</summary>
        /// <param name="input">The game input.</param>
        /// <param name="source">The source index.</param>
        internal void Release(AndroidControllerInputState input, int source)
        {
            var held = _touch[source] != 0 || _buttons[source] != 0;
            _touch[source] = 0;
            _buttons[source] = 0;
            _reportedAt[source] = -1;
            _appliedAt[source] = -1;
            _gated[source] = false;
            _resync[source] = false;
            // A new handle of the source must report neutral itself before it can arm input.
            _neutral[source] = false;
            if (held)
            {
                Changed(input, true, _observedMs);
            }
        }

        /// <summary>
        /// Records that a source lost records: its next observation seeds the held state without edges, and until then
        /// it is released at every batch end.
        /// </summary>
        /// <param name="source">The source index.</param>
        internal void MarkGap(int source)
        {
            _resync[source] = true;
            _neutral[source] = false;
        }

        /// <summary>Finishes one batch: lost and stale sources are released, then the frame is completed.</summary>
        /// <param name="input">The game input.</param>
        /// <param name="cutoffMs">The capture cutoff of the batch.</param>
        internal void End(AndroidControllerInputState input, long cutoffMs)
        {
            _observedMs = Math.Max(_observedMs, cutoffMs);
            var changed = false;
            for (var i = 0; i < _touch.Length; i++)
            {
                var held = _touch[i] != 0 || _buttons[i] != 0;
                if (_resync[i])
                {
                    // Nothing decoded after the lost records, so the held state of this source is unknown; the seed
                    // stays armed until an observation arrives, however many batches later.
                    _touch[i] = 0;
                    _buttons[i] = 0;
                    changed |= held;
                    continue;
                }
                if (IsStale(i, cutoffMs))
                {
                    // The expiry releases a held source for safety, but it is no neutral observation: a source whose
                    // latest report held a control still has to report neutral before input arms.
                    _gated[i] |= held;
                    _touch[i] = 0;
                    _buttons[i] = 0;
                    // The expiry keeps the ordering time in _appliedAt: an older snapshot stays outdated.
                    _reportedAt[i] = -1;
                    changed |= held;
                }
            }
            if (changed)
            {
                Changed(input, true, _observedMs);
            }
            TryArm(input, _observedMs);
            input.EndObservations();
        }

        /// <summary>Returns the last millisecond at which a source's held state is valid.</summary>
        /// <param name="source">The source index.</param>
        /// <returns>The capture time of its latest report plus <see cref="StaleMs"/>, inclusive; -1 for a source that does not expire or has not reported.</returns>
        internal long ValidUntil(int source)
        {
            return _expires[source] && _reportedAt[source] >= 0 ? _reportedAt[source] + StaleMs : -1;
        }

        /// <summary>Returns whether a source reported within <see cref="StaleMs"/> of a time.</summary>
        /// <param name="source">The source index.</param>
        /// <param name="nowMs">The time.</param>
        /// <returns>True for a source with a report that is not stale.</returns>
        internal bool IsLive(int source, long nowMs)
        {
            return _reportedAt[source] >= 0 && !IsStale(source, nowMs);
        }

        /// <summary>Returns the merged held touch sensors at a time, leaving out stale sources, without changing anything.</summary>
        /// <param name="nowMs">The time.</param>
        /// <returns>The held physical touch sensors.</returns>
        internal long PeekTouch(long nowMs)
        {
            var touch = 0L;
            for (var i = 0; i < _touch.Length; i++)
            {
                if (!IsStale(i, nowMs))
                {
                    touch |= _touch[i];
                }
            }
            return touch;
        }

        /// <summary>Returns the merged held buttons at a time, leaving out stale sources, without changing anything.</summary>
        /// <param name="nowMs">The time.</param>
        /// <returns>The held buttons by managed slot.</returns>
        internal int PeekButtons(long nowMs)
        {
            var buttons = 0;
            for (var i = 0; i < _buttons.Length; i++)
            {
                if (!IsStale(i, nowMs))
                {
                    buttons |= _buttons[i];
                }
            }
            return buttons;
        }

        /// <summary>
        /// Returns whether input is gated at a time: it awaits neutral, a source is gated, or a held source is stale
        /// and will be gated at the next batch end. Nothing is changed.
        /// </summary>
        /// <param name="nowMs">The time.</param>
        /// <returns>True when gated.</returns>
        internal bool PeekGated(long nowMs)
        {
            if (_awaitNeutral)
            {
                return true;
            }
            for (var i = 0; i < _touch.Length; i++)
            {
                if (_gated[i] || (IsStale(i, nowMs) && (_touch[i] != 0 || _buttons[i] != 0)))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Returns whether an expiring source has not reported for longer than <see cref="StaleMs"/>.</summary>
        /// <param name="source">The source index.</param>
        /// <param name="nowMs">The time.</param>
        /// <returns>True when stale.</returns>
        private bool IsStale(int source, long nowMs)
        {
            return _expires[source] && _reportedAt[source] >= 0 && nowMs - _reportedAt[source] > StaleMs;
        }

        /// <summary>Observes the merged held state, or arms input after a reset that awaits neutral.</summary>
        /// <param name="input">The game input.</param>
        /// <param name="countEdges">Whether rising edges count as clicks; false seeds the held state.</param>
        /// <param name="nowMs">The time of the observation, against which arming checks each neutral report's freshness.</param>
        private void Changed(AndroidControllerInputState input, bool countEdges, long nowMs)
        {
            if (_awaitNeutral)
            {
                // The report that arms input holds nothing, so it creates no edge.
                TryArm(input, nowMs);
                return;
            }
            var touch = 0L;
            var buttons = 0;
            for (var i = 0; i < _touch.Length; i++)
            {
                touch |= _touch[i];
                buttons |= _buttons[i];
            }
            for (var i = 0; i < _touchStates.Length; i++)
            {
                _touchStates[i] = (touch & (1L << i)) != 0;
            }
            for (var i = 0; i < _buttonStates.Length; i++)
            {
                _buttonStates[i] = (buttons & (1 << i)) != 0;
            }
            input.Observe(_touchStates, _buttonStates, countEdges);

        }

        /// <summary>
        /// Arms input once the latest decoded report of every required source was neutral and is still fresh, and
        /// every source is released; an expiry that released a held source never counts as neutral. Arming confirms
        /// to the game input that every button was released, so a press after it is a press after a release.
        /// </summary>
        /// <param name="input">The game input.</param>
        /// <param name="nowMs">The arming time: the latest capture or cutoff time observed across every source.</param>
        private void TryArm(AndroidControllerInputState input, long nowMs)
        {
            if (!_awaitNeutral)
            {
                return;
            }
            for (var i = 0; i < _touch.Length; i++)
            {
                if ((_required[i] && !IsFreshNeutral(i, nowMs)) || _touch[i] != 0 || _buttons[i] != 0)
                {
                    return;
                }
            }
            _awaitNeutral = false;
            input.ConfirmButtonsReleased();
        }

        /// <summary>
        /// Returns whether a source's latest decoded report was neutral and, for an expiring source, is still fresh at a
        /// time: no more than <see cref="StaleMs"/> old, inclusive.
        /// </summary>
        /// <param name="source">The source index.</param>
        /// <param name="nowMs">The time.</param>
        /// <returns>True for a fresh neutral report.</returns>
        private bool IsFreshNeutral(int source, long nowMs)
        {
            if (!_neutral[source])
            {
                return false;
            }
            return !_expires[source] || (_reportedAt[source] >= 0 && nowMs - _neutralAt[source] <= StaleMs);
        }

    }
}
