#nullable enable
using Godot;
using MajdataPlay.IO;
using MajdataPlay.IO.Storage;
using MajdataPlay.Utils;
using ManagedBass;
using ManagedBass.Fx;
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Decodes a repository track through MajdataPlay's BASS backend for Godot's audio mixer.</summary>
    internal sealed class TrackDecoder : IPcmSource
    {
        /// <summary>Original local track supplied to the offset analyzer.</summary>
        private readonly string _track;

        /// <summary>Provides BASS PCM for the same track used by the Godot transport.</summary>
        /// <param name="track">The selected source file.</param>
        internal TrackDecoder(string track)
        {
            _track = track;
        }

        /// <inheritdoc/>
        public ValueTask<float[]> DecodeMonoAsync(int sampleRate, CancellationToken token = default)
        {
            return DecodeInterleavedAsync(sampleRate, 1, token);
        }

        /// <inheritdoc/>
        public ValueTask<float[]> DecodeInterleavedAsync(int sampleRate, int channels, CancellationToken token = default)
        {
            return new ValueTask<float[]>(Task.Run(() =>
            {
                var bytes = FileSystem.File.Open(_track).ReadAllBytes();
                lock (DeviceLock)
                {
                    token.ThrowIfCancellationRequested();
                    if (AudioManager.UsesGodotMixer && !Bass.Init(Bass.NoSoundDevice, SampleRate))
                    {
                        throw new InvalidOperationException($"BASS initialization failed ({Bass.LastError}).");
                    }
                    try
                    {
                        RegisterDeviceDecoders();
                        return BassTrackPcm.FromMemory(bytes, sampleRate, channels, token);
                    }
                    finally
                    {
                        FreeDevice();
                    }
                }
            }, token));
        }

        /// <summary>Gets the PCM rate supplied to the Godot mixer.</summary>
        internal const int SampleRate = 48000;

        /// <summary>Serializes device creation across rapid cancellation and retry.</summary>
        private static readonly Lock DeviceLock = new();

        /// <summary>The native library directory from this checkout.</summary>
        private static string _directory = string.Empty;

        /// <summary>Registers the BASS bindings once for this project assembly.</summary>
        /// <param name="plugins">The absolute Unity plug-in directory.</param>
        internal static void Initialize(string plugins)
        {
            _directory = plugins;
            if (OperatingSystem.IsMacOS() && OS.HasFeature("editor"))
            {
                _directory += "/macOS";
            }
            NativeLibrary.SetDllImportResolver(typeof(Bass).Assembly, Resolve);
        }

        /// <summary>Loads the same platform binaries selected by Unity's plug-in importer.</summary>
        /// <param name="name">The native library requested by ManagedBass.</param>
        /// <param name="assembly">The importing assembly.</param>
        /// <param name="path">The runtime's search path policy.</param>
        /// <returns>The native handle, or zero to defer other bindings to the runtime.</returns>
        /// <exception cref="DllNotFoundException">The platform plug-in is unavailable.</exception>
        private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
        {
            if (OperatingSystem.IsIOS() && name == "__Internal")
            {
                return NativeLibrary.GetMainProgramHandle();
            }
            if (!name.StartsWith("bass", StringComparison.Ordinal))
            {
                return IntPtr.Zero;
            }
            if (OperatingSystem.IsMacOS())
            {
                return NativeLibrary.Load($"{_directory}/lib{name}.dylib");
            }
            if (OperatingSystem.IsAndroid())
            {
                return NativeLibrary.Load($"lib{name}.so");
            }
#if UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
            return NativeLibrary.Load(DesktopLibrary(name));
#else
            return IntPtr.Zero;
#endif
        }

#if UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
        /// <summary>Resolves the same desktop binary for P/Invoke and the BASS plugin registry.</summary>
        /// <param name="name">Native plugin name without a prefix or file extension.</param>
        /// <returns>Absolute path in the original or exported plugin directory.</returns>
        /// <exception cref="PlatformNotSupportedException">The checkout lacks a matching binary.</exception>
        private static string DesktopLibrary(string name)
        {
            if (OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.X64)
            {
                return $"{_directory}/Linux/x64/lib{name}.so";
            }
            if (OperatingSystem.IsWindows())
            {
                var folder = RuntimeInformation.ProcessArchitecture switch
                {
                    Architecture.X86 => "/x86",
                    Architecture.Arm64 => "/arm64",
                    Architecture.X64 when name is "bassopus" or "bass_aac" => "/x64",
                    Architecture.X64 => string.Empty,
                    _ => throw new PlatformNotSupportedException("No BASS device library for this Windows architecture.")
                };
                return $"{_directory}/Windows{folder}/{name}.dll";
            }
            throw new PlatformNotSupportedException("No BASS plugin set matches the platform.");
        }

        /// <summary>Loads the source Opus and AAC plugins before the first stream probe.</summary>
        /// <param name="opus">Opus plugin registration owned by the caller.</param>
        /// <param name="aac">AAC registration or zero on Windows ARM64, which lacks this plugin.</param>
        /// <exception cref="PlatformNotSupportedException">The checkout lacks a matching binary.</exception>
        internal static void RegisterDesktopDecoders(out int opus, out int aac)
        {
            opus = BassHelper.RegisterDecoderPlugin(DesktopLibrary("bassopus"));
            var hasAac = RuntimeInformation.ProcessArchitecture != Architecture.Arm64;
            aac = hasAac ? BassHelper.RegisterDecoderPlugin(DesktopLibrary("bass_aac")) : 0;
        }
#endif

        /// <summary>Wraps decoded interleaved PCM for gameplay and preview channels.</summary>
        /// <param name="pcm">Stereo signed 16-bit samples from the shared decoder.</param>
        /// <returns>The Godot playback stream owned by the caller.</returns>
        internal static AudioStreamWav CreateStream(byte[] pcm)
        {
            return new AudioStreamWav
            {
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = TrackDecoder.SampleRate,
                Stereo = true,
                LoopEnd = pcm.Length / (sizeof(short) * 2),
                Data = pcm
            };
        }

        /// <summary>Decodes a track on a worker and converts its interleaved samples to signed little-endian PCM16.</summary>
        /// <param name="track">The track selected by the chart loader.</param>
        /// <param name="token">Cancels a pending load on scene exit.</param>
        /// <param name="speed">Tempo ratio supplied to the existing BASS FX plug-in.</param>
        /// <returns>The stereo PCM bytes for an AudioStreamWav.</returns>
        /// <exception cref="OperationCanceledException">Playback was cancelled.</exception>
        /// <exception cref="InvalidOperationException">The decoder could not open or read the audio.</exception>
        internal static byte[] Decode(string track, CancellationToken token, float speed = 1)
        {
            token.ThrowIfCancellationRequested();
            var source = FileSystem.File.Open(track).ReadAllBytes();
            return Decode(source, token, speed);
        }

        /// <summary>Decodes the source bytes in the same serialized BASS device scope as local charts.</summary>
        /// <param name="source">Original encoded audio data.</param>
        /// <param name="token">Cancellation requested by the owning scene.</param>
        /// <param name="speed">Requested playback rate.</param>
        /// <returns>Interleaved stereo samples for an engine stream.</returns>
        internal static byte[] Decode(byte[] source, CancellationToken token, float speed = 1)
        {
            lock (DeviceLock)
            {
                token.ThrowIfCancellationRequested();
                return DecodeSamples(source, token, speed);
            }
        }

        /// <summary>Acquires the BASS decode device and releases it on all exit paths.</summary>
        /// <param name="source">The encoded track bytes.</param>
        /// <param name="token">Cancels the decode between blocks.</param>
        /// <param name="speed">Playback tempo relative to the source.</param>
        /// <returns>Interleaved signed PCM samples.</returns>
        /// <exception cref="InvalidOperationException">The decoder failed to initialize or mix the track.</exception>
        /// <exception cref="OperationCanceledException">The scene closed during decoding.</exception>
        private static byte[] DecodeSamples(byte[] source, CancellationToken token, float speed)
        {
            if (AudioManager.UsesGodotMixer && !Bass.Init(Bass.NoSoundDevice, SampleRate))
            {
                throw new InvalidOperationException($"BASS initialization failed ({Bass.LastError}).");
            }
            try
            {
                RegisterDeviceDecoders();
                var samples = speed == 1 ? BassTrackPcm.FromMemory(source, SampleRate, 2, token)
                    : DecodeTempo(source, speed, token);
                if (samples.Length == 0)
                {
                    throw new InvalidOperationException("The selected track contains no audio frames.");
                }
                var bytes = new byte[checked(samples.Length * sizeof(short))];
                var pcm = MemoryMarshal.Cast<byte, short>(bytes.AsSpan());
                for (var i = 0; i < samples.Length; i++)
                {
                    pcm[i] = (short)Math.Clamp(samples[i] * 32768f, short.MinValue, short.MaxValue);
                }
                return bytes;
            }
            finally
            {
                FreeDevice();
            }
        }

#if GODOT_MOBILE || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
        /// <summary>Opus registration owned by the current locked decode device.</summary>
        private static int s_opus;
#endif
#if GODOT_ANDROID || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
        /// <summary>AAC registration owned by the current locked decode device.</summary>
        private static int s_aac;
#endif

        /// <summary>Registers the device's plugins before BASS probes a stream from memory.</summary>
        private static void RegisterDeviceDecoders()
        {
            if (!AudioManager.UsesGodotMixer)
            {
                return;
            }
#if GODOT_ANDROID
            s_opus = BassHelper.RegisterDecoderPlugin("libbassopus.so");
            s_aac = BassHelper.RegisterDecoderPlugin("libbass_aac.so");
#elif GODOT_IOS
            s_opus = BassHelper.RegisterDecoderPlugin("bassopus");
#elif UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
            RegisterDesktopDecoders(out s_opus, out s_aac);
#endif
        }

        /// <summary>Releases BASS streams before unregistering the device codecs, under the device lock.</summary>
        private static void FreeDevice()
        {
            if (!AudioManager.UsesGodotMixer)
            {
                return;
            }
            Bass.Free();
#if GODOT_ANDROID || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
            if (s_aac != 0)
            {
                Bass.PluginFree(s_aac);
                s_aac = 0;
            }
#endif
#if GODOT_MOBILE || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
            if (s_opus != 0)
            {
                Bass.PluginFree(s_opus);
                s_opus = 0;
            }
#endif
        }

        /// <summary>Uses the original BASS FX tempo channel and keeps the encoded buffer pinned until both streams close.</summary>
        /// <param name="source">The installed track bytes.</param>
        /// <param name="speed">Requested source seconds per output second.</param>
        /// <param name="token">Cancelled when the scene exits.</param>
        /// <returns>The stereo float samples for the tempo-adjusted track.</returns>
        /// <exception cref="InvalidOperationException">BASS FX could not apply the requested tempo.</exception>
        /// <exception cref="OperationCanceledException">Playback was cancelled during decoding.</exception>
        private static unsafe float[] DecodeTempo(byte[] source, float speed, CancellationToken token)
        {
            fixed (byte* buffer = source)
            {
                var channel = BassHelper.CreateStream((IntPtr)buffer, 0, source.LongLength, BassFlags.Decode | BassFlags.Prescan);
                var tempo = 0;
                try
                {
                    tempo = BassFx.TempoCreate(channel, BassFlags.Decode | BassFlags.Prescan);
                    if (tempo == 0 || !Bass.ChannelSetAttribute(tempo, ChannelAttribute.Tempo, (speed - 1) * 100f))
                    {
                        throw new InvalidOperationException($"BASS FX rejected the playback speed {speed} ({Bass.LastError}).");
                    }
                    return BassTrackPcm.FromDecodeChannel(tempo, SampleRate, 2, token);
                }
                finally
                {
                    if (tempo != 0)
                    {
                        Bass.StreamFree(tempo);
                    }
                    Bass.StreamFree(channel);
                }
            }
        }
    }
}
