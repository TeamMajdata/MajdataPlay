#nullable enable
namespace MajdataPlay.Timer
{
    /// <summary>What the audio output knows in one frame about the music that is being heard.</summary>
    internal readonly struct MusicReference
    {
        /// <summary>Gets the position being heard in output seconds, or null when it is unknown.</summary>
        internal double? HeardSeconds { get; init; }

        /// <summary>Gets how far the answer track is ahead of the music in output seconds, or null when either position is unknown.</summary>
        internal double? AnswerLeadSeconds { get; init; }

        /// <summary>Gets the time from mixing a frame until it is heard, or null while the output has not reported it.</summary>
        internal double? LatencySeconds { get; init; }
    }
}
