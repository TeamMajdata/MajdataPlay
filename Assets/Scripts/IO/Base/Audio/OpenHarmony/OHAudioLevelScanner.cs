#if UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using System;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Measures the loudness and the peak of a track through a decoder of its own.</summary>
    internal static class OHAudioLevelScanner
    {
        /// <summary>Decodes a whole track at its own format and measures its level.</summary>
        /// <param name="track">The track.</param>
        /// <returns>
        /// The measured level, or <see cref="AudioLevel.Unmeasured"/> when the track cannot be measured. A failure is logged
        /// instead of thrown, because a track that can be played must not fail to load over its level.
        /// </returns>
        internal static AudioLevel Measure(OHAudioTrack track)
        {
            try
            {
                var format = track.Format;
                using var decoder = OHAudioDecoder.Create(track, format.SampleRate, format.Channels);
                var meter = new AudioLevelMeter(format);
                using var chunk = Pool<float>.Rent(meter.ChunkLength);
                var buffer = chunk.AsSpan(0, meter.ChunkLength);
                int count;
                while ((count = decoder.Read(buffer)) > 0)
                {
                    meter.Add(buffer.Slice(0, count));
                }
                return meter.GetLevel();
            }
            catch (Exception e)
            {
                MajDebug.LogWarning(OHAudioLog.Tag, $"[Loudness] Cannot measure the track, playing it without normalization: {e.Message}");
                return AudioLevel.Unmeasured;
            }
        }
    }
}
#endif
