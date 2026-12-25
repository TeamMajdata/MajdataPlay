#if UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Diagnostics;
using System;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Captures the stereo mix of a MajAudio engine, before the global playback volume is applied.</summary>
    /// <remarks>The engine captures on its audio thread into a buffer of its own, so no managed code runs there.</remarks>
    internal sealed class OHAudioRecorder : OHAudioHandle, IAudioRecorder
    {
        /// <summary>Takes ownership of a recorder.</summary>
        /// <param name="pointer">The recorder.</param>
        /// <param name="format">The format of the engine's output.</param>
        private OHAudioRecorder(IntPtr pointer, AudioTrackFormat format) : base(pointer)
        {
            SampleRate = format.SampleRate;
            Channels = format.Channels;
        }

        /// <inheritdoc/>
        public int SampleRate { get; }

        /// <inheritdoc/>
        public int Channels { get; }

        /// <inheritdoc/>
        public bool IsRecording => GetStatus().Recording != 0;

        /// <inheritdoc/>
        public long DroppedFrames => GetStatus().DroppedFrames;

        /// <inheritdoc/>
        public TimeSpan PlaybackDelay => TimeSpan.FromTicks((long)(GetStatus().PlaybackDelaySeconds * TimeSpan.TicksPerSecond));

        /// <summary>Creates a stopped recorder.</summary>
        /// <param name="engine">The engine whose mix is captured.</param>
        /// <param name="bufferSeconds">The number of seconds buffered for a slow consumer.</param>
        /// <returns>The recorder, which stops delivering audio when the engine is released.</returns>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        /// <exception cref="OHAudioException">The recorder cannot be created.</exception>
        internal static unsafe OHAudioRecorder Create(OHAudioEngine engine, int bufferSeconds)
        {
            var format = engine.OutputFormat;
            var pointer = IntPtr.Zero;
            using (var borrowed = engine.Borrow())
            {
                var result = OHAudioNative.RecorderCreate(borrowed.Pointer, checked(format.SampleRate * bufferSeconds), &pointer);
                OHAudioException.ThrowIfFailed(result, "Creating the audio recorder");
            }
            return new OHAudioRecorder(pointer, format);
        }

        /// <inheritdoc/>
        /// <exception cref="OHAudioException">The engine has been released or cannot start the capture.</exception>
        public void Start()
        {
            using var recorder = Borrow();
            var result = OHAudioCommand.Submit(recorder.Pointer, 0, static (target, _) => OHAudioNative.RecorderStart(target));
            OHAudioException.ThrowIfFailed(result, "Starting the audio recorder");
        }

        /// <inheritdoc/>
        public void Stop()
        {
            using var recorder = Borrow();
            var wasRecording = IsRecording;
            OHAudioLog.ReportFailure(OHAudioNative.RecorderStop(recorder.Pointer), nameof(Stop));
            if (wasRecording)
            {
                ReportRecording(GetStatus());
            }
        }

        /// <inheritdoc/>
        public unsafe int Read(Span<float> destination)
        {
            using var recorder = Borrow();
            fixed (float* samples = destination)
            {
                var frames = OHAudioNative.RecorderRead(recorder.Pointer, samples, destination.Length / Channels);
                OHAudioLog.ReportFailure((OHAudioResult)Math.Min(frames, 0), nameof(Read));
                return Math.Max(frames, 0) * Channels;
            }
        }

        /// <inheritdoc/>
        protected override bool ReleaseHandle()
        {
            OHAudioNative.RecorderDestroy(handle);
            return true;
        }

        /// <summary>Reads the state of the recorder.</summary>
        /// <returns>The state, or an empty one after the disposal.</returns>
        private unsafe OHAudioRecorderStatus GetStatus()
        {
            var status = new OHAudioRecorderStatus { StructSize = (uint)sizeof(OHAudioRecorderStatus) };
            try
            {
                using var recorder = Borrow();
                OHAudioLog.ReportFailure(OHAudioNative.RecorderGetStatus(recorder.Pointer, &status), nameof(GetStatus));
            }
            catch (ObjectDisposedException)
            {
                // The properties stay readable after the disposal, like those of the other recorders.
            }
            return status;
        }

        /// <summary>Logs the outcome of a finished recording.</summary>
        /// <param name="status">The state after the stop.</param>
        private static void ReportRecording(in OHAudioRecorderStatus status)
        {
            if (status.DroppedFrames > 0 || status.SilentFrames > 0)
            {
                MajDebug.LogWarning(nameof(OHAudioRecorder), $"Incomplete audio: dropped {status.DroppedFrames} frames, filled output gaps "
                    + $"with {status.SilentFrames} silent frames");
            }
            MajDebug.LogInfo(nameof(OHAudioRecorder), $"The first captured frame was played {status.PlaybackDelaySeconds * 1000:F1} ms after Start");
        }
    }
}
#endif
