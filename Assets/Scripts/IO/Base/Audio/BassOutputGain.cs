#if !UNITY_OPENHARMONY || UNITY_EDITOR
#nullable enable
using ManagedBass;
using System;
using System.Runtime.InteropServices;

namespace MajdataPlay.IO
{
    /// <summary>Applies playback volume to a BASS output after all recording taps, including when muted.</summary>
    internal sealed class BassOutputGain : IDisposable
    {
        /// <summary>Holds the output channel owned by the audio manager.</summary>
        private readonly int _channel;
        /// <summary>Holds the native volume effect, or zero after disposal.</summary>
        private int _effect;

        /// <summary>Matches BASS_FX_VOLUME_PARAM on both 32-bit and 64-bit platforms.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct VolumeParameters
        {
            /// <summary>Specifies the final linear volume.</summary>
            public float Target;
            /// <summary>Specifies the starting linear volume.</summary>
            public float Current;
            /// <summary>Specifies the transition duration in seconds.</summary>
            public float Time;
            /// <summary>Specifies the BASS transition curve as a 32-bit DWORD.</summary>
            public uint Curve;
        }

        /// <summary>Attaches a native effect at the lowest priority so the recorder sees the unattenuated mix.</summary>
        /// <param name="channel">The final device stream or decoding mixer.</param>
        /// <param name="volume">The initial playback volume.</param>
        /// <exception cref="InvalidOperationException">BASS cannot attach or initialize the effect.</exception>
        public BassOutputGain(int channel, float volume)
        {
            _channel = channel;
            _effect = Bass.ChannelSetFX(channel, EffectType.Volume, int.MinValue);
            if (_effect == 0 || !TrySet(volume))
            {
                var error = Bass.LastError;
                Dispose();
                throw new InvalidOperationException($"Cannot set BASS playback volume on the output mix: {error}");
            }
        }

        /// <summary>Updates playback immediately without changing the samples received by a recorder.</summary>
        /// <param name="volume">The playback volume, clamped to the range from zero to one.</param>
        /// <returns>Whether the native effect is still available and accepted the volume.</returns>
        public unsafe bool TrySet(float volume)
        {
            var gain = volume > 0f ? Math.Min(volume, 1f) : 0f;
            var parameters = new VolumeParameters { Target = gain, Current = gain, Time = 0f, Curve = 0 };
            return _effect != 0 && Bass.FXSetParameters(_effect, (IntPtr)(&parameters));
        }

        /// <summary>Detaches the volume effect without freeing the shared channel or any capture tap.</summary>
        public void Dispose()
        {
            if (_effect != 0)
            {
                Bass.ChannelRemoveFX(_channel, _effect);
                _effect = 0;
            }
        }
    }
}
#endif
