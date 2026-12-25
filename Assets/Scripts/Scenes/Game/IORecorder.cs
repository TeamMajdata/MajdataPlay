using MajdataNet.Client.Models;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.Settings;
using System;
using System.Collections.Generic;

#nullable enable
namespace MajdataPlay.Scenes.Game
{
    /// <summary>Records the state changes of the physical buttons and sensors during one play.</summary>
    /// <remarks>
    /// The events are ordered by timestamp, and the states of one input always alternate, starting with a press.
    /// A play that cannot be recorded completely yields no recording instead of a truncated one.
    /// </remarks>
    internal sealed class IORecorder
    {
        /// <summary>The version of the event format produced by this recorder.</summary>
        /// <remarks>
        /// Version 1 has the following meaning.
        /// <para>
        /// Input numbers are physical zones: the <see cref="SensorArea"/> value of a sensor, with both center halves
        /// merged, and 128 plus the <see cref="ButtonZone"/> value of a button. Chart mirroring and rotation and using
        /// the button ring for touch notes are not undone.
        /// </para>
        /// <para>
        /// Timestamps are whole milliseconds of the gameplay clock, which is zero at the start of the music, negative in
        /// the lead-in, and advances in real time. The player's audio and judge offsets and the playback speed are not
        /// removed, because they shift and scale the notes instead of the clock.
        /// </para>
        /// <para>
        /// A press has the time at which it physically happened when that is known, even if
        /// <see cref="DebugOptions.InputTimestampJudge"/> is off and the notes were judged at the frame time. Any other
        /// change has the time of the frame that observed it.
        /// </para>
        /// <para>
        /// A second contact on a held input is a release and a press with the same timestamp. An input that is still
        /// held when the recording ends has no closing release.
        /// </para>
        /// </remarks>
        internal const byte FormatVersion = 1;

        /// <summary>The input number of the first button.</summary>
        private const int FirstButtonId = 128;

        /// <summary>The number of distinct input numbers.</summary>
        private const int InputIdCount = 256;

        /// <summary>The initial event capacity, which covers most plays without growing the list.</summary>
        private const int InitialCapacity = 8192;

        /// <summary>The number of timestamp units per second.</summary>
        private const double MillisecondsPerSecond = 1000;

        /// <summary>The recorded events ordered by timestamp, or null when the recording is finished or abandoned.</summary>
        private List<InputRecord>? _records = new(InitialCapacity);

        /// <summary>The finished recording, or null while recording and after abandoning it.</summary>
        private ReadOnlyMemory<InputRecord>? _result;

        /// <summary>The last recorded state of each input, indexed by input number.</summary>
        private readonly bool[] _isOn = new bool[InputIdCount];

        /// <summary>The timestamp of the last event of each input, indexed by input number.</summary>
        private readonly int[] _lastTimestamps = new int[InputIdCount];

        /// <summary>Creates a recorder that considers every input released.</summary>
        internal IORecorder()
        {
            Array.Fill(_lastTimestamps, int.MinValue);
        }

        /// <summary>Creates the recorder of a play, unless the play is not eligible for a recording.</summary>
        /// <param name="song">The song being played.</param>
        /// <param name="isPracticeMode">Whether only a part of the chart is being practiced.</param>
        /// <param name="mods">The mods selected by the player.</param>
        /// <returns>The recorder for an online song played outside practice without score-blocking mods, or null.</returns>
        internal static IORecorder? CreateFor(ISongDetail song, bool isPracticeMode, ModOptions mods)
        {
            var isRegularOnlinePlay = song is OnlineSongDetail && !isPracticeMode;
            var canRecord = isRegularOnlinePlay && !mods.IsAnyModActive();
            return canRecord ? new IORecorder() : null;
        }

        /// <summary>Records the state changes of one input frame, or does nothing once the recording has ended.</summary>
        /// <param name="buttons">The button states of this frame, indexed by <see cref="ButtonZone"/>.</param>
        /// <param name="sensors">The sensor states of this frame, indexed by <see cref="SensorArea"/>.</param>
        /// <param name="clicks">The presses received in this frame.</param>
        /// <param name="timeProvider">The gameplay clock of this frame.</param>
        internal void Record(ReadOnlySpan<SwitchStatus> buttons, ReadOnlySpan<SwitchStatus> sensors,
            InputClickFrame.View clicks, INoteTimeProvider timeProvider)
        {
            for (var i = 0; i < buttons.Length && _records is not null; i++)
            {
                // The function keys have no click records.
                var buttonClicks = i < InputClickFrame.ButtonCount ? clicks.GetButtonClicks(i) : Array.Empty<long>();
                RecordInput((byte)(FirstButtonId + i), buttons[i], buttonClicks, timeProvider);
            }
            for (var i = 0; i < sensors.Length && _records is not null; i++)
            {
                RecordInput((byte)i, sensors[i], clicks.GetSensorClicks(i), timeProvider);
            }
        }

        /// <summary>Ends the recording. Later input is ignored and later calls return the same events.</summary>
        /// <returns>The events, which stay valid after this recorder is gone, or null if the recording is incomplete.</returns>
        internal ReadOnlyMemory<InputRecord>? Finish()
        {
            if (_records is not null)
            {
                _result = new ReadOnlyMemory<InputRecord>(_records.ToArray());
                _records = null;
            }
            return _result;
        }

        /// <summary>Records the presses of one input and the state it has at the end of the frame.</summary>
        /// <param name="inputId">The input number.</param>
        /// <param name="status">The state of the input in this frame.</param>
        /// <param name="clicks">The input-clock timestamps of the presses, with zero for an undated press.</param>
        /// <param name="timeProvider">The gameplay clock of this frame.</param>
        private void RecordInput(byte inputId, SwitchStatus status, IReadOnlyList<long> clicks, INoteTimeProvider timeProvider)
        {
            for (var i = 0; i < clicks.Count; i++)
            {
                if (!timeProvider.TryGetMusicTimeAt(clicks[i], out var clickSeconds))
                {
                    clickSeconds = timeProvider.ThisFrameSec;
                }
                if (_isOn[inputId] && !TryAdd(inputId, false, clickSeconds))
                {
                    return;
                }
                if (!TryAdd(inputId, true, clickSeconds))
                {
                    return;
                }
            }

            // A touchscreen can deliver a press that is already released, so the clicks alone do not tell the final state.
            var isOn = status == SwitchStatus.On;
            if (_isOn[inputId] != isOn)
            {
                TryAdd(inputId, isOn, timeProvider.ThisFrameSec);
            }
        }

        /// <summary>Inserts a state change at its place in time, or abandons the recording if it cannot be represented.</summary>
        /// <param name="inputId">The input number.</param>
        /// <param name="isOn">The new state of the input.</param>
        /// <param name="seconds">The gameplay clock time of the change in seconds.</param>
        /// <returns>Whether the change was recorded.</returns>
        private bool TryAdd(byte inputId, bool isOn, float seconds)
        {
            if (_records is not { } records)
            {
                return false;
            }

            var milliseconds = Math.Round(seconds * MillisecondsPerSecond);
            // The comparison is also false for a time that is not a number.
            var isRepresentable = milliseconds >= int.MinValue && milliseconds <= int.MaxValue;
            if (!isRepresentable)
            {
                Abandon($"an input at {seconds} s is outside the timestamp range");
                return false;
            }
            if (records.Count >= GameIORecord.MaxRecordsPerPlay)
            {
                Abandon($"it exceeds {GameIORecord.MaxRecordsPerPlay} events");
                return false;
            }

            var timestamp = Math.Max((int)milliseconds, _lastTimestamps[inputId]);
            // Only a press dated before this frame can precede recorded events, so the position is close to the end.
            var index = records.Count;
            while (index > 0 && records[index - 1].TimestampMs > timestamp)
            {
                index--;
            }
            records.Insert(index, new InputRecord(inputId, isOn, timestamp));
            _isOn[inputId] = isOn;
            _lastTimestamps[inputId] = timestamp;
            return true;
        }

        /// <summary>Stops recording and releases the events of an incomplete recording.</summary>
        /// <param name="reason">Why the recording is incomplete.</param>
        private void Abandon(string reason)
        {
            _records = null;
            MajDebug.LogWarning(nameof(IORecorder), $"The input recording of this play was discarded: {reason}");
        }
    }
}
