using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>
    /// What a track measured when it was decoded, and the playback gain that follows. The track itself is never
    /// changed. The zero-initialized value is <see cref="Unmeasured"/>.
    /// </summary>
    public readonly struct AudioLevel
    {
        /// <summary>
        /// The integrated loudness, in LUFS, that normalization brings every track to. A 2026-12-23 sample of 14 bundled
        /// chart tracks measured -14.5 to -6.1 LUFS with a median of about -8. The target sits a little under that
        /// middle, so music stays near its old level relative to the answer and tap sounds, which are not normalized.
        /// </summary>
        public const double TargetLufs = -10;

        /// <summary>The integrated loudness in LUFS; meaningful only when <see cref="HasLoudness"/> is set.</summary>
        private readonly double _loudness;

        /// <summary>Creates a level from the measurements of a decoded track.</summary>
        /// <param name="peak">The largest sample magnitude, clamped to 0 to 1; NaN is treated as unknown.</param>
        /// <param name="loudness">The integrated loudness in LUFS; NaN or an infinity means it was not measured.</param>
        public AudioLevel(float peak, double loudness)
        {
            Peak = float.IsNaN(peak) ? 0 : Math.Clamp(peak, 0f, 1f);
            HasLoudness = !double.IsNaN(loudness) && !double.IsInfinity(loudness);
            _loudness = HasLoudness ? loudness : 0;
        }

        /// <summary>Gets the level of a track that was not measured, which plays at a gain of 1.</summary>
        public static AudioLevel Unmeasured => default;

        /// <summary>Gets the sample peak from 0 to 1; 0 means that it is unknown or that the track is silent.</summary>
        public float Peak { get; }

        /// <summary>Gets the integrated loudness in LUFS, or <see cref="double.NaN"/> when it was not measured.</summary>
        public double Loudness => HasLoudness ? _loudness : double.NaN;

        /// <summary>Gets whether the integrated loudness was measured.</summary>
        public bool HasLoudness { get; }

        /// <summary>
        /// Gets the linear playback gain. Without loudness normalization the peak is brought to full scale. With it the
        /// loudness is brought to <see cref="TargetLufs"/>, but the peak is never lifted past full scale, so a quiet and
        /// dynamic track stops short of the target instead of clipping.
        /// </summary>
        /// <param name="normalizeLoudness">Whether to aim at the common loudness when it was measured.</param>
        /// <returns>The linear gain to play the track at.</returns>
        public float Gain(bool normalizeLoudness)
        {
            var peakGain = Peak > 0 ? 1 / Peak : 1;
            if (!normalizeLoudness || !HasLoudness)
            {
                return peakGain;
            }

            var loudnessGain = Math.Pow(10, (TargetLufs - _loudness) / 20);
            return (float)Math.Min(peakGain, loudnessGain);
        }
    }
}
