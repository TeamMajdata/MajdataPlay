#nullable enable
using UnityEngine;

namespace MajdataPlay.IO
{
    /// <summary>Passes the mix of the <see cref="AudioListener"/> on the same object to a <see cref="UnityAudioRecorder"/>.</summary>
    /// <remarks>
    /// Unity runs <c>OnAudioFilterRead</c> as a filter of the listener, on its audio thread and only while this component is
    /// enabled. The samples are never changed, so playback sounds the same with and without a tap.
    /// </remarks>
    internal sealed class UnityAudioTap : MonoBehaviour
    {
        /// <summary>Receives the mix; the audio thread reads it while the main thread may clear it.</summary>
        private volatile UnityAudioRecorder? _recorder;

        /// <summary>Sets the recorder that receives the mix, or null to detach it.</summary>
        /// <param name="recorder">The recorder, which outlives the attachment.</param>
        internal void SetRecorder(UnityAudioRecorder? recorder)
        {
            _recorder = recorder;
        }

        /// <summary>Forwards one block of the mix.</summary>
        /// <param name="data">The interleaved samples, borrowed for the duration of the call.</param>
        /// <param name="channels">The number of interleaved channels.</param>
        private void OnAudioFilterRead(float[] data, int channels)
        {
            _recorder?.Capture(data, channels);
        }
    }
}
