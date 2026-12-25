#if !UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using MajdataPlay.Utils;
using ManagedBass;
using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Measures the loudness and the peak of an encoded track through a decode stream of its own.</summary>
    internal static class BassAudioLevelScanner
    {
        /// <summary>The largest number of samples decoded at once, over all channels.</summary>
        private const int ChunkSamples = 16384;

        /// <summary>Decodes a whole encoded track and measures its level.</summary>
        /// <param name="data">The address of the encoded file, which the caller keeps pinned for the duration of the call.</param>
        /// <param name="length">The length of the encoded file in bytes.</param>
        /// <returns>
        /// The measured level, or <see cref="AudioLevel.Unmeasured"/> when the track cannot be measured. A failure is logged
        /// instead of thrown, because a track that can be played must not fail to load over its level.
        /// </returns>
        /// <remarks>
        /// The track is opened a second time, so the channels that play it are never moved. When decoding fails partway, the
        /// level covers the part before the failure.
        /// </remarks>
        internal static AudioLevel Measure(IntPtr data, long length)
        {
            var decode = 0;
            try
            {
                decode = BassHelper.CreateStream(data, 0, length, BassFlags.Decode | BassFlags.Float);
                return MeasureStream(decode);
            }
            catch (Exception e)
            {
                MajDebug.LogWarning("Audio", $"[Loudness] Cannot measure the track, playing it without normalization: {e.Message}");
                return AudioLevel.Unmeasured;
            }
            finally
            {
                if (decode != 0)
                {
                    Bass.StreamFree(decode);
                }
            }
        }

        /// <summary>Reads a decode stream to its end and measures its level.</summary>
        /// <param name="decode">The float decode stream, positioned at its start.</param>
        /// <returns>The measured level.</returns>
        /// <exception cref="InvalidOperationException">BASS cannot describe the stream or does not decode it to float.</exception>
        private static AudioLevel MeasureStream(int decode)
        {
            if (!Bass.ChannelGetInfo(decode, out var info) || info.Channels <= 0)
            {
                throw new InvalidOperationException($"Cannot read the track format: {Bass.LastError}");
            }
            if ((info.Flags & BassFlags.Float) == 0)
            {
                throw new InvalidOperationException("The decoder did not return float samples.");
            }

            var meter = new LoudnessMeter(info.Frequency, info.Channels);
            // A rented array can be longer than requested, so the read size is kept to whole frames separately.
            var chunkLength = Math.Max(1, ChunkSamples / info.Channels) * info.Channels;
            using var chunk = Pool<float>.Rent(chunkLength);
            var buffer = chunk.AsArray();
            while (true)
            {
                var bytes = Bass.ChannelGetData(decode, buffer, chunkLength * sizeof(float));
                if (bytes <= 0)
                {
                    var error = Bass.LastError;
                    if (bytes < 0 && error != Errors.Ended)
                    {
                        MajDebug.LogWarning("Audio", $"[Loudness] Decoding stopped before the end of the track: {error}");
                    }
                    break;
                }

                var samples = buffer.AsSpan(0, bytes / sizeof(float));
                for (var i = 0; i < samples.Length; i++)
                {
                    // The playback streams decode to 16 bits and clip at full scale.
                    samples[i] = Math.Clamp(samples[i], -1f, 1f);
                }
                meter.Add(samples);
            }

            var level = new AudioLevel(meter.Peak, meter.GetIntegratedLoudness());
            MajDebug.LogInfo("Audio", $"[Loudness] {level.Loudness:F2} LUFS, peak {level.Peak:F3} at {info.Frequency} Hz, {info.Channels} channels");
            return level;
        }
    }
}
#endif
