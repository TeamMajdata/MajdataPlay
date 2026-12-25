using MajdataPlay.Diagnostics;
using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Measures the level of a track block by block, so every backend that decodes it arrives at the same gain.</summary>
    internal sealed class AudioLevelMeter
    {
        /// <summary>The largest number of samples in one block, over all channels.</summary>
        private const int MaximumChunkSamples = 16384;

        /// <summary>The format of the measured samples.</summary>
        private readonly AudioTrackFormat _format;

        /// <summary>Accumulates the loudness and the peak.</summary>
        private readonly LoudnessMeter _meter;

        /// <summary>Creates a meter for one track.</summary>
        /// <param name="format">The format of the samples that will be added.</param>
        internal AudioLevelMeter(AudioTrackFormat format)
        {
            _format = format;
            _meter = new LoudnessMeter(format.SampleRate, format.Channels);
            ChunkLength = Math.Max(1, MaximumChunkSamples / format.Channels) * format.Channels;
        }

        /// <summary>Gets the number of samples to decode at once, which is a whole number of frames.</summary>
        internal int ChunkLength { get; }

        /// <summary>Measures the next samples of the track.</summary>
        /// <param name="samples">The interleaved samples, which are clamped in place.</param>
        internal void Add(Span<float> samples)
        {
            for (var i = 0; i < samples.Length; i++)
            {
                // The BASS playback streams decode to 16 bits and clip at full scale.
                samples[i] = Math.Clamp(samples[i], -1f, 1f);
            }
            _meter.Add(samples);
        }

        /// <summary>Evaluates the samples added so far and logs the result.</summary>
        /// <returns>The measured level.</returns>
        internal AudioLevel GetLevel()
        {
            var level = new AudioLevel(_meter.Peak, _meter.GetIntegratedLoudness());
            MajDebug.LogInfo("Audio", $"[Loudness] {level.Loudness:F2} LUFS, peak {level.Peak:F3} at {_format.SampleRate} Hz, {_format.Channels} channels");
            return level;
        }
    }
}
