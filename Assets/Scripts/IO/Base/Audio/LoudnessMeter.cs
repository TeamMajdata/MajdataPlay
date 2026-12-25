using System;
using System.Collections.Generic;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>
    /// Measures the integrated loudness (LUFS) and sample peak of interleaved float PCM per ITU-R BS.1770-4: K-weighting,
    /// 400 ms blocks overlapping by 75 %, an absolute gate at -70 LUFS and a relative gate 10 LU below the
    /// absolute-gated loudness. Samples must be added in order; the meter is not thread safe.
    /// </summary>
    public sealed class LoudnessMeter
    {
        /// <summary>The loudness in LUFS that a block must exceed to count at all.</summary>
        private const double AbsoluteGateLufs = -70;

        /// <summary>The offset in LU from the absolute-gated loudness to the relative gate.</summary>
        private const double RelativeGateLu = -10;

        /// <summary>The constant BS.1770 adds when it converts a weighted mean square to LUFS.</summary>
        private const double LoudnessOffset = -0.691;

        /// <summary>The number of sub-blocks in one second; a sub-block is the 100 ms hop between blocks.</summary>
        private const int SubBlocksPerSecond = 10;

        /// <summary>The number of sub-blocks in one 400 ms block.</summary>
        private const int SubBlocksPerBlock = 4;

        /// <summary>The number of filter delay elements kept for each channel.</summary>
        private const int StatesPerChannel = 4;

        /// <summary>The first numerator coefficient of the high shelf (head effect), which runs before the high pass.</summary>
        private readonly double _shelfB0;

        /// <summary>The second numerator coefficient of the high shelf.</summary>
        private readonly double _shelfB1;

        /// <summary>The third numerator coefficient of the high shelf.</summary>
        private readonly double _shelfB2;

        /// <summary>The second denominator coefficient of the high shelf.</summary>
        private readonly double _shelfA1;

        /// <summary>The third denominator coefficient of the high shelf.</summary>
        private readonly double _shelfA2;

        /// <summary>The second denominator coefficient of the high pass (RLB curve), whose numerator is 1, -2, 1.</summary>
        private readonly double _passA1;

        /// <summary>The third denominator coefficient of the high pass.</summary>
        private readonly double _passA2;

        /// <summary>The filter memory: two delay elements of the shelf, then two of the high pass, for each channel.</summary>
        private readonly double[] _state;

        /// <summary>The weight of each channel in the power sum.</summary>
        private readonly double[] _weights;

        /// <summary>The number of interleaved channels.</summary>
        private readonly int _channels;

        /// <summary>The number of frames in one 100 ms sub-block.</summary>
        private readonly int _subBlockFrames;

        /// <summary>The weighted sum of squares of each finished sub-block.</summary>
        private readonly List<double> _subBlocks = new();

        /// <summary>The weighted sum of squares of the sub-block being filled.</summary>
        private double _currentSum;

        /// <summary>The number of frames already in the sub-block being filled.</summary>
        private int _currentFrames;

        /// <summary>Creates a meter for one track.</summary>
        /// <param name="sampleRate">The sample rate of the PCM in Hz.</param>
        /// <param name="channels">The number of interleaved channels.</param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="sampleRate"/> or <paramref name="channels"/> is not positive.
        /// </exception>
        public LoudnessMeter(int sampleRate, int channels)
        {
            if (sampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "The sample rate must be positive.");
            }

            if (channels <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(channels), channels, "The channel count must be positive.");
            }

            _channels = channels;
            _subBlockFrames = Math.Max(1, sampleRate / SubBlocksPerSecond);
            _state = new double[channels * StatesPerChannel];
            _weights = CreateWeights(channels);

            // These are the filter definitions behind the 48 kHz coefficients of BS.1770, so any rate measures the same.
            var shelfK = Math.Tan(Math.PI * 1681.974450955533 / sampleRate);
            var shelfQ = 0.7071752369554196;
            var shelfHighGain = Math.Pow(10, 3.999843853973347 / 20);
            var shelfBandGain = Math.Pow(shelfHighGain, 0.4996667741545416);
            var shelfA0 = 1 + (shelfK / shelfQ) + (shelfK * shelfK);
            _shelfB0 = (shelfHighGain + (shelfBandGain * shelfK / shelfQ) + (shelfK * shelfK)) / shelfA0;
            _shelfB1 = 2 * ((shelfK * shelfK) - shelfHighGain) / shelfA0;
            _shelfB2 = (shelfHighGain - (shelfBandGain * shelfK / shelfQ) + (shelfK * shelfK)) / shelfA0;
            _shelfA1 = 2 * ((shelfK * shelfK) - 1) / shelfA0;
            _shelfA2 = (1 - (shelfK / shelfQ) + (shelfK * shelfK)) / shelfA0;

            var passK = Math.Tan(Math.PI * 38.13547087602444 / sampleRate);
            var passQ = 0.5003270373238773;
            var passA0 = 1 + (passK / passQ) + (passK * passK);
            _passA1 = 2 * ((passK * passK) - 1) / passA0;
            _passA2 = (1 - (passK / passQ) + (passK * passK)) / passA0;
        }

        /// <summary>Gets the largest sample magnitude added so far.</summary>
        public float Peak { get; private set; }

        /// <summary>Measures the next samples of the track.</summary>
        /// <param name="samples">The interleaved samples; a trailing partial frame is ignored.</param>
        public void Add(ReadOnlySpan<float> samples)
        {
            // The loop runs for every sample of a track, so it works on locals instead of fields.
            var shelfB0 = _shelfB0;
            var shelfB1 = _shelfB1;
            var shelfB2 = _shelfB2;
            var shelfA1 = _shelfA1;
            var shelfA2 = _shelfA2;
            var passA1 = _passA1;
            var passA2 = _passA2;
            var state = _state;
            var weights = _weights;
            var channels = _channels;
            var subBlockFrames = _subBlockFrames;
            var currentSum = _currentSum;
            var currentFrames = _currentFrames;
            var peak = Peak;

            var count = samples.Length - (samples.Length % channels);
            for (var frameStart = 0; frameStart < count; frameStart += channels)
            {
                var frameSum = 0.0;
                for (var channel = 0; channel < channels; channel++)
                {
                    var sample = samples[frameStart + channel];
                    var magnitude = Math.Abs(sample);
                    if (magnitude > peak)
                    {
                        peak = magnitude;
                    }

                    // Both biquads are in transposed direct form II.
                    var s = channel * StatesPerChannel;
                    var shelved = (shelfB0 * sample) + state[s];
                    state[s] = (shelfB1 * sample) - (shelfA1 * shelved) + state[s + 1];
                    state[s + 1] = (shelfB2 * sample) - (shelfA2 * shelved);
                    var weighted = shelved + state[s + 2];
                    state[s + 2] = (-2 * shelved) - (passA1 * weighted) + state[s + 3];
                    state[s + 3] = shelved - (passA2 * weighted);
                    frameSum += weights[channel] * weighted * weighted;
                }

                currentSum += frameSum;
                currentFrames++;
                if (currentFrames == subBlockFrames)
                {
                    _subBlocks.Add(currentSum);
                    currentSum = 0;
                    currentFrames = 0;
                }
            }

            _currentSum = currentSum;
            _currentFrames = currentFrames;
            Peak = peak;
        }

        /// <summary>Calculates the gated loudness of everything added so far.</summary>
        /// <returns>
        /// The integrated loudness in LUFS, or <see cref="double.NaN"/> when the audio is shorter than one 400 ms block or
        /// silent (no block is above -70 LUFS).
        /// </returns>
        public double GetIntegratedLoudness()
        {
            var blockCount = _subBlocks.Count - SubBlocksPerBlock + 1;
            if (blockCount <= 0)
            {
                return double.NaN;
            }

            var powers = new double[blockCount];
            for (var i = 0; i < blockCount; i++)
            {
                var sum = _subBlocks[i] + _subBlocks[i + 1] + _subBlocks[i + 2] + _subBlocks[i + 3];
                powers[i] = sum / ((double)SubBlocksPerBlock * _subBlockFrames);
            }

            var absoluteGate = ToPower(AbsoluteGateLufs);
            var relativeGate = ToPower(ToLoudness(MeanAbove(powers, absoluteGate)) + RelativeGateLu);
            var gatedPower = MeanAbove(powers, Math.Max(absoluteGate, relativeGate));
            return gatedPower > 0 ? ToLoudness(gatedPower) : double.NaN;
        }

        /// <summary>
        /// Creates the weight of each channel in the power sum. Mono plays on both speakers, so it counts as two identical
        /// channels; 5.1 follows BS.1770 (no LFE, surrounds +1.5 dB); other layouts weigh every channel alike.
        /// </summary>
        /// <param name="channels">The number of interleaved channels.</param>
        /// <returns>One weight for each channel.</returns>
        private static double[] CreateWeights(int channels)
        {
            if (channels == 1)
            {
                return new[] { 2.0 };
            }

            if (channels == 6)
            {
                return new[] { 1.0, 1.0, 1.0, 0.0, 1.41, 1.41 };
            }

            var weights = new double[channels];
            Array.Fill(weights, 1.0);
            return weights;
        }

        /// <summary>Converts a weighted mean square to loudness.</summary>
        /// <param name="power">The weighted mean square.</param>
        /// <returns>The loudness in LUFS, or negative infinity when there is no power.</returns>
        private static double ToLoudness(double power)
        {
            return power > 0 ? LoudnessOffset + (10 * Math.Log10(power)) : double.NegativeInfinity;
        }

        /// <summary>Converts loudness to a weighted mean square.</summary>
        /// <param name="loudness">The loudness in LUFS.</param>
        /// <returns>The weighted mean square.</returns>
        private static double ToPower(double loudness)
        {
            return Math.Pow(10, (loudness - LoudnessOffset) / 10);
        }

        /// <summary>Averages the block powers strictly above a gate.</summary>
        /// <param name="powers">The block powers.</param>
        /// <param name="gate">The power that a block must exceed to count.</param>
        /// <returns>The mean of the counted powers, or 0 when no block counts.</returns>
        private static double MeanAbove(double[] powers, double gate)
        {
            var sum = 0.0;
            var count = 0;
            foreach (var power in powers)
            {
                if (power > gate)
                {
                    sum += power;
                    count++;
                }
            }

            return count > 0 ? sum / count : 0;
        }
    }
}
