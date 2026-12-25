#nullable enable
namespace MajdataPlay
{
    /// <summary>Describes one state change of a physical gameplay input during a play.</summary>
    public readonly struct InputRecord
    {
        /// <summary>Gets the number of the physical zone, with sensors from 0 through 127 and buttons from 128 through 255.</summary>
        /// <remarks>Chart mirroring and rotation and using the button ring for touch notes are not undone.</remarks>
        public byte InputId { get; }

        /// <summary>Gets a value indicating whether the input was pressed rather than released.</summary>
        public bool IsOn { get; }

        /// <summary>Gets the gameplay clock time of the change in milliseconds.</summary>
        /// <remarks>
        /// The clock is zero at the start of the music, negative in the lead-in, and advances in real time. The
        /// player's audio and judge offsets and the playback speed are not removed.
        /// </remarks>
        public int TimestampMs { get; }

        /// <summary>Creates a state change.</summary>
        /// <param name="inputId">The number of the physical zone, with sensors from 0 and buttons from 128.</param>
        /// <param name="isOn">Whether the input was pressed rather than released.</param>
        /// <param name="timestampMs">The gameplay clock time of the change in milliseconds.</param>
        public InputRecord(byte inputId, bool isOn, int timestampMs)
        {
            InputId = inputId;
            IsOn = isOn;
            TimestampMs = timestampMs;
        }
    }
}
