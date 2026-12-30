#if !UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Diagnostics;
using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Creates the BASS sample that plays a rendered answer track.</summary>
    internal static class BassAnswerTrack
    {
        /// <summary>Creates the answer track sample on the current BASS backend.</summary>
        /// <param name="content">The track content.</param>
        /// <param name="useMixer">Whether the sample must be mixed into the global mixer instead of playing on the device.</param>
        /// <param name="globalMixer">The global mixer; ignored when <paramref name="useMixer"/> is false.</param>
        /// <param name="tempo">Whether the track needs the tempo stream the music sample uses.</param>
        /// <param name="preRollFrames">The number of silent frames to prepend to the track.</param>
        /// <returns>The sample, or null when BASS cannot create the track.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="content"/> is null.</exception>
        internal static AudioSampleWrap? TryCreate(AnswerTrackContent content, bool useMixer, int globalMixer, bool tempo,
            long preRollFrames = 0)
        {
            if (content is null)
            {
                throw new ArgumentNullException(nameof(content));
            }

            AnswerTrackRenderer renderer;
            try
            {
                renderer = new AnswerTrackRenderer(content);
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                return null;
            }

            return BassVirtualTrack.TryCreate(renderer, useMixer, globalMixer, tempo, preRollFrames);
        }
    }
}
#endif
