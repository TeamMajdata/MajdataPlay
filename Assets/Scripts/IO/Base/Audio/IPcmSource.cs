using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.IO
{
    /// <summary>Exposes the audio behind a sample as raw PCM, for analysis that needs the waveform.</summary>
    public interface IPcmSource
    {
        /// <summary>Decodes the whole track to mono float at the given sample rate.</summary>
        /// <param name="sampleRate">The sample rate of the returned samples.</param>
        /// <param name="token">Cancels the decode between blocks.</param>
        /// <returns>The mono samples.</returns>
        /// <exception cref="System.NotSupportedException">This backend cannot expose its samples.</exception>
        /// <exception cref="System.ObjectDisposedException">The sample has been disposed.</exception>
        /// <exception cref="System.OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        ValueTask<float[]> DecodeMonoAsync(int sampleRate, CancellationToken token = default);

        /// <summary>Decodes the whole track to interleaved float at the given sample rate and channel count.</summary>
        /// <param name="sampleRate">The sample rate of the returned samples.</param>
        /// <param name="channels">The channel count of the returned samples.</param>
        /// <param name="token">Cancels the decode between blocks.</param>
        /// <returns>The interleaved samples.</returns>
        /// <exception cref="System.NotSupportedException">This backend cannot expose its samples.</exception>
        /// <exception cref="System.ObjectDisposedException">The sample has been disposed.</exception>
        /// <exception cref="System.OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        ValueTask<float[]> DecodeInterleavedAsync(int sampleRate, int channels, CancellationToken token = default);
    }
}
