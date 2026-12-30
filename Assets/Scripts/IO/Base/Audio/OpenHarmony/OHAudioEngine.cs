#if UNITY_OPENHARMONY || UNITY_EDITOR
using System;
using System.Threading;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Owns the MajAudio engine, which mixes every channel into the one output stream of the game.</summary>
    /// <remarks>Every member may be called from any thread.</remarks>
    internal sealed class OHAudioEngine : OHAudioHandle
    {
        /// <summary>The channel count of the output and of every recording.</summary>
        internal const int OutputChannels = 2;

        /// <summary>Cancelled at the disposal. It is never disposed, because it holds no resources and other threads may still use it.</summary>
        private readonly CancellationTokenSource _closing = new CancellationTokenSource();

        /// <summary>Takes ownership of an engine.</summary>
        /// <param name="pointer">The engine.</param>
        private OHAudioEngine(IntPtr pointer) : base(pointer)
        {
            OutputFormat = new AudioTrackFormat(GetStatus().SampleRate, OutputChannels);
        }

        /// <summary>Gets the format in which the engine mixes.</summary>
        internal AudioTrackFormat OutputFormat { get; }

        /// <summary>Gets the token that is cancelled when the engine is disposed, before the device stops.</summary>
        /// <remarks>
        /// Opening a download borrows the engine for as long as the connection stalls, and the library does not wake it. Whoever
        /// waits like this must stop at this token, or the engine would outlive its disposal.
        /// </remarks>
        internal CancellationToken Closing => _closing.Token;

        /// <summary>Opens the audio device, preferably through its low-latency path.</summary>
        /// <returns>The running engine.</returns>
        /// <exception cref="OHAudioException">The library is missing or does not match, or the device cannot be opened.</exception>
        internal static OHAudioEngine CreateForDevice()
        {
            return Create(new OHAudioEngineConfig
            {
                Output = OHAudioOutput.Device,
                LowLatency = 1,
            });
        }

        /// <summary>Creates an engine.</summary>
        /// <param name="config">The output selection; its size field is set here.</param>
        /// <returns>The running engine.</returns>
        /// <exception cref="OHAudioException">The library is missing or does not match, or the output cannot be opened.</exception>
        internal static unsafe OHAudioEngine Create(OHAudioEngineConfig config)
        {
            EnsureLibraryMatches();
            config.StructSize = (uint)sizeof(OHAudioEngineConfig);
            var pointer = IntPtr.Zero;
            OHAudioException.ThrowIfFailed(OHAudioNative.EngineCreate(&config, &pointer), "Creating the audio engine");
            return new OHAudioEngine(pointer);
        }

        /// <summary>Stops or restarts the device; channels keep their state and position.</summary>
        /// <param name="isSuspended">Whether the game is in the background.</param>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        internal void SetSuspended(bool isSuspended)
        {
            using var engine = Borrow();
            OHAudioLog.ReportFailure(OHAudioNative.EngineSetSuspended(engine.Pointer, isSuspended ? 1 : 0), nameof(SetSuspended));
        }

        /// <summary>Scales everything that is heard, but not what recorders capture.</summary>
        /// <param name="volume">The linear volume from 0 to 1.</param>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        internal void SetMasterVolume(float volume)
        {
            using var engine = Borrow();
            var result = OHAudioCommand.Submit(engine.Pointer, volume, static (target, value) => OHAudioNative.EngineSetMasterVolume(target, value));
            OHAudioLog.ReportFailure(result, nameof(SetMasterVolume));
        }

        /// <summary>Sets the gains from the two mixed channels to the two output channels.</summary>
        /// <param name="matrix">The gains, indexed by the output channel and then by the mixed channel.</param>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        internal unsafe void SetOutputMatrix(float[,] matrix)
        {
            var gains = stackalloc float[OutputChannels * OutputChannels];
            for (var output = 0; output < OutputChannels; output++)
            {
                for (var input = 0; input < OutputChannels; input++)
                {
                    gains[output * OutputChannels + input] = matrix[output, input];
                }
            }
            using var engine = Borrow();
            var result = OHAudioCommand.Submit(engine.Pointer, (IntPtr)gains,
                static (target, values) => OHAudioNative.EngineSetOutputMatrix(target, (float*)values));
            OHAudioLog.ReportFailure(result, nameof(SetOutputMatrix));
        }

        /// <summary>Reads the state of the engine without allocating.</summary>
        /// <returns>The state.</returns>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        internal unsafe OHAudioEngineStatus GetStatus()
        {
            var status = new OHAudioEngineStatus { StructSize = (uint)sizeof(OHAudioEngineStatus) };
            using var engine = Borrow();
            OHAudioLog.ReportFailure(OHAudioNative.EngineGetStatus(engine.Pointer, &status), nameof(GetStatus));
            return status;
        }

        /// <summary>Collects the channel commands of the calling thread and keeps the engine alive until <see cref="EndGroup"/>.</summary>
        /// <returns>True when a group was opened and must be ended on this thread.</returns>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        internal bool TryBeginGroup()
        {
            var isBorrowed = false;
            DangerousAddRef(ref isBorrowed);
            var result = OHAudioNative.EngineBeginGroup(handle);
            if (result >= OHAudioResult.Ok)
            {
                return true;
            }
            DangerousRelease();
            OHAudioLog.ReportFailure(result, nameof(TryBeginGroup));
            return false;
        }

        /// <summary>Submits the collected commands, so channels started by them begin at the same output frame.</summary>
        /// <remarks>The library drops a group that does not fit into its queue of 2048 commands. That is logged as an error.</remarks>
        internal void EndGroup()
        {
            var result = OHAudioNative.EngineEndGroup(handle);
            DangerousRelease();
            OHAudioLog.ReportFailure(result, nameof(EndGroup));
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _closing.Cancel();
            }
            base.Dispose(disposing);
        }

        /// <inheritdoc/>
        protected override bool ReleaseHandle()
        {
            OHAudioNative.EngineDestroy(handle);
            return true;
        }

        /// <summary>Checks that the library can be loaded and speaks the interface these sources were written for.</summary>
        /// <exception cref="OHAudioException">The library is missing or has another interface version.</exception>
        private static void EnsureLibraryMatches()
        {
            int version;
            try
            {
                version = OHAudioNative.GetApiVersion();
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                throw new OHAudioException("The MajAudio library cannot be loaded.", OHAudioResult.Unavailable, e);
            }
            if (version != OHAudioNative.ApiVersion)
            {
                throw new OHAudioException($"The MajAudio library has interface version {version} instead of {OHAudioNative.ApiVersion}.",
                    OHAudioResult.Unavailable);
            }
        }
    }
}
#endif
