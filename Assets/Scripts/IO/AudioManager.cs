#if UNITY_EDITOR_WIN || (!UNITY_EDITOR && UNITY_STANDALONE_WIN)
#define BASS_AAC_WINDOWS
#endif
#if BASS_AAC_WINDOWS || (!UNITY_EDITOR && UNITY_ANDROID)
#define BASS_AAC_PLUGIN
#endif
using System.Collections.Generic;
using AOT;
using ManagedBass;
using ManagedBass.Mix;
#if UNITY_STANDALONE_WIN
using ManagedBass.Wasapi;
using ManagedBass.Asio;
#endif
using UnityEngine;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MajdataPlay.Extensions;
using MajdataPlay.Settings;
using MajdataPlay.Numerics;
using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.Storage;
using MajdataPlay.Net;


#nullable enable
namespace MajdataPlay.IO
{
    public class AudioManager : MonoBehaviour
    {
        /// <summary>Gets the levels that route the stereo bus to the speakers, with one row per output channel.</summary>
        public static float[,] MixingMatrix { get; private set; } = new float[0, 0];

        private List<AudioSampleWrap> SFXSamples = new();

        /// <summary>Holds the stereo bus that WASAPI and ASIO samples join and recorders capture.</summary>
        private static int BassGlobalMixer = -114514;
        /// <summary>Holds the mixer that feeds the WASAPI or ASIO device with one channel per speaker, or zero without one.</summary>
        private static int s_bassOutputMixer;
        /// <summary>Holds the seconds of output audio an audio recorder buffers for a slow consumer.</summary>
        private const int AudioRecorderBufferSeconds = 4;
        /// <summary>Holds BASSmix's BASS_ATTRIB_MIXER_THREADS attribute, which ManagedBass does not name.</summary>
        private const ChannelAttribute MixerThreadsAttribute = (ChannelAttribute)86017;
        /// <summary>Holds the number of threads that render the sources of the stereo bus and the output mixer; one renders them on the device's output thread.</summary>
        /// <remarks>
        /// With more threads, BASSmix hands sources to its own worker threads and the output thread waits for them. Under the CPU
        /// load of a scene switch those workers run late and the device underruns: in WASAPI shared mode 8 threads lost 10-164 ms
        /// of output under load, while one thread lost none, even with 100 sources.
        /// </remarks>
        private const int GlobalMixerThreads = 1;
        /// <summary>Holds the shared BassSimple stream for output volume and recording taps.</summary>
        private static int s_bassDeviceOutputStream;
        /// <summary>Applies global volume once, downstream from capture and all track gains.</summary>
        private static BassOutputGain? s_bassOutputGain;
        /// <summary>Synchronizes replacing the output gain between the main thread and BASS threads.</summary>
        private static readonly object s_outputGainLock = new();
        /// <summary>The unattenuated value of BASS global volume settings.</summary>
        private const int BassFullVolume = 10000;
        /// <summary>Indicates that stream volume is protecting playback until the device effect is restored.</summary>
        private static volatile bool s_outputGainPending;
        /// <summary>Prevents a device change from unmuting playback while the app is paused.</summary>
        private static bool s_bassOutputPaused;
        /// <summary>The earliest unscaled time to retry after a failed main-thread attempt.</summary>
        private double _nextOutputGainRetry;
        /// <summary>Roots the native sync callback for IL2CPP and Mono.</summary>
        private static readonly SyncProcedure s_outputStreamFreedProcedure = OnOutputStreamFreed;
#if UNITY_IOS || UNITY_EDITOR_OSX
        /// <summary>BASS resolves this name to the embedded iOS framework or the macOS dylib.</summary>
        internal const string AppleOpusPluginName = "bassopus";
#endif
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        /// <summary>Owns the Opus registration made by this manager, if any.</summary>
        private int _opusPlugin;
#endif
#if BASS_AAC_PLUGIN
        /// <summary>Owns the AAC registration made by this manager, if any.</summary>
        private int _aacPlugin;
#endif

        /// <summary>Preserves per-source master volume on backends without a usable output effect.</summary>
        internal static float BassSourceGain
        {
            get
            {
                lock (s_outputGainLock)
                {
                    if (s_bassOutputGain is not null || s_outputGainPending)
                    {
                        return 1f;
                    }
                    return MajEnv.UserSettings.Volume.Global.Clamp(0, 1);
                }
            }
        }

        public bool PlayDebug;

        private static bool _isInited = false;

        private void Awake()
        {
            Majdata<AudioManager>.SetAsSingleton(this);
        }
        internal void Init()
        {
            if (_isInited)
            {
                return;
            }
            _isInited = true;
            try
            {
                var sfxDirectory = MajEnv.AssetsDirectory.FindDirectory("SFX");
                var voiceDirectory = MajEnv.AssetsDirectory.FindDirectory("Voice");

                DontDestroyOnLoad(this);

                var backend = MajEnv.SystemSettings.Audio.Backend;
                var isBassBackend = backend is (SoundBackendOption.BassSimple or SoundBackendOption.Asio or SoundBackendOption.Wasapi);
#if UNITY_STANDALONE_WIN
                var wasapiOptions = MajEnv.SystemSettings.Audio.Wasapi;
                var asioOptions = MajEnv.SystemSettings.Audio.Asio;

                var deviceIndex = asioOptions.DeviceIndex;

#endif
#if UNITY_ANDROID || UNITY_IOS || !UNITY_STANDALONE_WIN
                switch (backend)
                {
                    case SoundBackendOption.BassSimple:
                    case SoundBackendOption.Unity:
                        break;
                    default:

#if UNITY_STANDALONE || UNITY_IOS || UNITY_ANDROID
                        backend = SoundBackendOption.BassSimple;
#else
                        backend = SoundBackendOption.Unity;
#endif
                        MajEnv.SystemSettings.Audio.Backend = backend;
                        MajDebug.LogDebug($"[Audio]Fallback to {backend}");
                        break;
                }
#endif
                if (isBassBackend)
                {
                    var bassAudioOptions = MajEnv.SystemSettings.Audio.Bass;
                    bassAudioOptions.UpdatePeriodMs = bassAudioOptions.UpdatePeriodMs.Clamp(5, 100);
                    bassAudioOptions.BufferLengthMs = bassAudioOptions.BufferLengthMs.Clamp(bassAudioOptions.UpdatePeriodMs + 1, 5000);
                    bassAudioOptions.DeviceUpdatePeriodMs = bassAudioOptions.DeviceUpdatePeriodMs.Clamp(1, int.MaxValue);
                    bassAudioOptions.DeviceBufferLengthMs = bassAudioOptions.DeviceBufferLengthMs.Clamp(bassAudioOptions.DeviceUpdatePeriodMs * 2, int.MaxValue);
                    var @return = default(bool);
#if UNITY_ANDROID // Android Only (AAudio Config)
                    @return = Bass.Configure(Configuration.AndroidAAudio, bassAudioOptions.EnableAAudio);
                    MajDebug.LogInfo("Audio", $"[Bass]Set AndroidAAudio: {@return}");
                    Bass.LastError.LogInfo();
#endif
                    @return = Bass.Configure(Configuration.UpdatePeriod, bassAudioOptions.UpdatePeriodMs);
                    MajDebug.LogInfo("Audio", $"[Bass]Set UpdatePeriod: {@return}");
                    Bass.LastError.LogInfo();
                    @return = Bass.Configure(Configuration.PlaybackBufferLength, bassAudioOptions.BufferLengthMs);
                    MajDebug.LogInfo("Audio", $"[Bass]Set PlaybackBufferLength: {@return}");
                    Bass.LastError.LogInfo();
                    @return = Bass.Configure(Configuration.DevicePeriod, bassAudioOptions.DeviceUpdatePeriodMs);
                    MajDebug.LogInfo("Audio", $"[Bass]Set DevicePeriod: {@return}");
                    Bass.LastError.LogInfo();
                    @return = Bass.Configure(Configuration.DeviceBufferLength, bassAudioOptions.DeviceBufferLengthMs);
                    MajDebug.LogInfo("Audio", $"[Bass]Set DeviceBufferLength: {@return}");
                    Bass.LastError.LogInfo();

                    Bass.Configure(Configuration.DevNonStop, true);
                }
                switch (backend)
                {
#if UNITY_STANDALONE_WIN
                    case SoundBackendOption.Asio:
                        {
                            MajDebug.LogInfo("Audio", "[Bass]Init: " + Bass.Init(Bass.NoSoundDevice));
                            var asioCount = BassAsio.DeviceCount;
                            for (int i = 0; i < asioCount; i++)
                            {
                                BassAsio.GetDeviceInfo(i, out var info);
                                var text = "[BassAsio]ASIO Device " + i + ": " + info.Name;
                                if (i == deviceIndex)
                                {
                                    text += " (Selected)";
                                }
                                MajDebug.LogInfo("Audio", text);
                            }

                            MajDebug.LogInfo("Audio", "[BassAsio]Init: " + BassAsio.Init(deviceIndex, AsioInitFlags.Thread));
                            Bass.LastError.LogInfo();
                            var asioInfo = BassAsio.Info;
                            var deviceInfo = BassAsio.GetDeviceInfo(BassAsio.CurrentDevice);
                            BassAsio.Rate = asioOptions.SampleRate;
                            s_bassOutputMixer = BassMix.CreateMixerStream((int)BassAsio.Rate, asioInfo.Outputs, BassFlags.MixerNonStop | BassFlags.Decode | BassFlags.Float);
                            Bass.ChannelSetAttribute(s_bassOutputMixer, ChannelAttribute.Buffer, 0);
                            Bass.ChannelSetAttribute(s_bassOutputMixer, MixerThreadsAttribute, GlobalMixerThreads);
                            //BassAsio.ChannelEnable(false, 0, asioProcedure, IntPtr.Zero);
                            BassAsio.ChannelEnableBass(false, 0, s_bassOutputMixer, true);
                            BassAsio.ChannelSetFormat(false, 0, AsioSampleFormat.Float);
                            //we dont use Asio.Inputs because we only use stero channels
                            for (int i = 1; i < 2; i++)
                            {
                                if (!BassAsio.ChannelJoin(false, i, 0)) // let channel i follow channel 0
                                {
                                    MajDebug.LogError("Audio", $"[BassAsio]ASIO Channel {i} Join to 0 Failed: " + BassAsio.LastError);
                                }
                                else
                                {
                                    BassAsio.ChannelSetFormat(false, i, AsioSampleFormat.Float);
                                }
                            }
                            MajDebug.LogInfo("Audio", $"[BassAsio]Channel count: {asioInfo.Outputs}");
                            GenerateMixingMatrix(asioInfo.Outputs);
                            CreateGlobalMixer();

                            BassAsio.Start();
                        }
                        break;
                    case SoundBackendOption.Wasapi:
                        {
                            MajDebug.LogInfo("Audio", "[Bass]Init: " + Bass.Init(Bass.NoSoundDevice));
                            var isExclusiveRequest = wasapiOptions.Exclusive;
                            var isRawMode = wasapiOptions.RawMode;
                            var isAsyncMode = wasapiOptions.AsyncMode;
                            bool wasapiOk = false;
                            // Priority order: exclusive+raw > exclusive > shared+raw > shared
                            // Start from user config, fall through on failure.
                            var combos = new (bool exclusive, bool raw)[]
                            {
                                (true,  true),
                                (true,  false),
                                (false, true),
                                (false, false),
                            };
                            int startIdx = 0;
                            for (int i = 0; i < combos.Length; i++)
                            {
                                if (combos[i].exclusive == isExclusiveRequest && combos[i].raw == isRawMode)
                                {
                                    startIdx = i;
                                    break;
                                }
                            }

                            int successIdx = -1;
                            for (int i = startIdx; i < combos.Length; i++)
                            {
                                var (exclusive, raw) = combos[i];
                                var flags = WasapiInitFlags.EventDriven;
                                if (exclusive)
                                {
                                    flags |= WasapiInitFlags.Exclusive;
                                    if (isAsyncMode)
                                    {
                                        flags |= WasapiInitFlags.Async;
                                    }
                                }
                                else
                                {
                                    flags |= WasapiInitFlags.Shared;
                                }
                                if (raw)
                                {
                                    flags |= WasapiInitFlags.Raw;
                                }
                                float buffer = exclusive ? wasapiOptions.BufferSize : 0f;
                                float period = exclusive ? wasapiOptions.Period : 0f;
                                wasapiOk = TryInitWasapiOutput(flags, buffer, period);
                                MajDebug.LogInfo("Audio", $"[BassWasapi]Init (exclusive={exclusive}, raw={raw}): {wasapiOk}");
                                Bass.LastError.LogInfo();
                                if (wasapiOk)
                                {
                                    successIdx = i;
                                    break;
                                }
                            }

                            if (!wasapiOk)
                            {
                                MajDebug.LogError("Audio", "[BassWasapi]All WASAPI init combinations failed");
                            }
                            else
                            {
                                if (successIdx != startIdx)
                                {
                                    var (exclusive, raw) = combos[successIdx];
                                    MajDebug.LogWarning("Audio", $"[BassWasapi]WASAPI fallback: config requested (exclusive={isExclusiveRequest}, raw={isRawMode}) but succeeded with (exclusive={exclusive}, raw={raw})");
                                }
                                BassWasapi.GetInfo(out var wasapiInfo);
                                MajDebug.LogInfo("Audio", $"[BassWasapi]Channel count: {wasapiInfo.Channels}");
                                GenerateMixingMatrix(wasapiInfo.Channels);
                                CreateGlobalMixer();
                                BassWasapi.Start();
                            }
                        }
                        break;
#endif
                    case SoundBackendOption.BassSimple:
                        {
                            MajDebug.LogInfo("Audio", "[Bass]Init: " + Bass.Init());
                            Bass.LastError.LogInfo();
#if UNITY_ANDROID && !UNITY_EDITOR
                            _opusPlugin = RegisterDecoderPlugin("libbassopus.so");
                            _aacPlugin = RegisterDecoderPlugin("libbass_aac.so");
#elif UNITY_IOS && !UNITY_EDITOR
                            _opusPlugin = RegisterDecoderPlugin(AppleOpusPluginName);
#endif
                            GenerateMixingMatrix(Bass.Info.SpeakerCount);
                        }
                        break;
                }
                if (isBassBackend)
                {
#if BASS_AAC_WINDOWS
                    _aacPlugin = RegisterDecoderPlugin(GetWindowsAacPluginPath());
#endif
                    ConfigureBassOutputGain(backend);
                    var info = Bass.Info;
                    MajDebug.LogInfo("Audio", $"[Bass]Min playback buffer length: {info.MinBufferLength}");
                    MajDebug.LogInfo("Audio", $"[Bass]Current device buffer length: {Bass.GetConfig(Configuration.DeviceBufferLength)}");
                    MajDebug.LogInfo("Audio", $"[Bass]Current device period: {Bass.GetConfig(Configuration.DevicePeriod)}");
                    MajDebug.LogInfo("Audio", $"[Bass]Channel count: {Bass.Info.SpeakerCount}");
                }
                InitSFXSample(sfxDirectory, isVoice: false);
                InitSFXSample(voiceDirectory, isVoice: true);

                if (isBassBackend)
                {
                    Bass.LastError.LogInfo();
                }

                if (PlayDebug)
                {
                    InputManager.BindAnyArea(OnAnyAreaDown);
                }
                ReadVolumeFromSettings();
                GameManager.OnAppPause += OnAppPause;
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
        }
#if UNITY_STANDALONE_WIN
        /// <summary>Initializes the default WASAPI output in one mode and lets BASSWASAPI pull the output mixer natively.</summary>
        /// <remarks>
        /// A managed output callback would register the WASAPI output thread with the managed runtime, whose garbage collections
        /// suspend every registered thread, so a blocking collection such as the one during a scene load would starve the device.
        /// Native feeding needs the mixer before initialization and plays it in the mixer's own format, so the format that this mode
        /// selects is read first with a push-mode initialization that is freed again. Push mode rejects event-driven buffering, which
        /// does not affect the format, so that flag is left out of the probe.
        /// </remarks>
        /// <param name="flags">The WASAPI mode flags.</param>
        /// <param name="buffer">The device buffer length in seconds, or zero for the default.</param>
        /// <param name="period">The device update period in seconds, or zero for the default.</param>
        /// <returns>True when the output is initialized and <see cref="s_bassOutputMixer"/> feeds it; false when this mode is unavailable.</returns>
        private static bool TryInitWasapiOutput(WasapiInitFlags flags, float buffer, float period)
        {
            var probeFlags = flags & ~WasapiInitFlags.EventDriven;
            if (!BassWasapi.InitEx(BassWasapi.DefaultDevice, 0, 0, probeFlags, buffer, period, BassWasapi.WasapiProc_Push))
            {
                return false;
            }
            var hasInfo = BassWasapi.GetInfo(out var info);
            BassWasapi.Free();
            if (!hasInfo)
            {
                return false;
            }

            var mixer = BassMix.CreateMixerStream(info.Frequency, info.Channels, BassFlags.MixerNonStop | BassFlags.Decode | BassFlags.Float);
            if (mixer == 0)
            {
                return false;
            }
            Bass.ChannelSetAttribute(mixer, ChannelAttribute.Buffer, 0);
            Bass.ChannelSetAttribute(mixer, MixerThreadsAttribute, GlobalMixerThreads);
            if (!BassWasapi.InitEx(BassWasapi.DefaultDevice, info.Frequency, info.Channels, flags, buffer, period, BassWasapi.WasapiProc_Bass, (IntPtr)mixer))
            {
                Bass.StreamFree(mixer);
                return false;
            }
            s_bassOutputMixer = mixer;
            return true;
        }
        /// <summary>Creates the stereo bus and routes it to the output mixer through <see cref="MixingMatrix"/>.</summary>
        /// <remarks>On failure the global mixer stays unavailable, so samples fail to load instead of playing on wrong speakers.</remarks>
        private static void CreateGlobalMixer()
        {
            try
            {
                BassGlobalMixer = BassStereoBus.Create(s_bassOutputMixer, MixingMatrix);
                Bass.ChannelSetAttribute(BassGlobalMixer, ChannelAttribute.Buffer, 0);
                Bass.ChannelSetAttribute(BassGlobalMixer, MixerThreadsAttribute, GlobalMixerThreads);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException)
            {
                BassGlobalMixer = 0;
                MajDebug.LogError("Audio", $"[Bass]Cannot create the stereo bus: {error.Message}");
            }
        }
#endif
        /// <summary>Loads every file of a streaming assets sound directory through the entries its backend enumerates.</summary>
        /// <param name="directory">The sound directory, or null when the streaming assets do not provide it.</param>
        /// <param name="isVoice">Whether the directory holds voice samples instead of sound effects.</param>
        private void InitSFXSample(StorageDirectory? directory, bool isVoice)
        {
            if (directory is null)
            {
                MajDebug.LogWarning($"[Audio]{(isVoice ? "Voice" : "SFX")} directory does not exist");
                return;
            }
            foreach (var entry in directory.EnumerateEntries())
            {
                if (entry.IsDirectory || entry.Name.EndsWith(".meta"))
                {
                    continue;
                }
                var fileName = entry.Name;
                var sample = LoadMusic(entry.Location, false, false);
                if (sample.IsEmpty)
                {
                    // The shared empty sample must keep its own name and type.
                    SFXSamples.Add(sample);
                    continue;
                }
                sample.Name = fileName;

                //group the samples
                sample.SampleType = fileName switch
                {
                    var _ when isVoice => SFXSampleType.Voice,
                    "tap_ex.wav" => SFXSampleType.Ex,
                    "touch_hanabi.wav" => SFXSampleType.Hanabi,
                    var p when p.StartsWith("bgm") => SFXSampleType.BGM,
                    var p when p.StartsWith("answer") => SFXSampleType.Answer,
                    var p when p.StartsWith("break") => SFXSampleType.Break,
                    var p when p.StartsWith("slide") => SFXSampleType.Slide,
                    var p when p.StartsWith("tap") => SFXSampleType.Tap,
                    var p when p.StartsWith("touch") => SFXSampleType.Touch,
                    _ => sample.SampleType
                };
                SFXSamples.Add((sample));
            }
        }
        private void OnAnyAreaDown(object sender, InputEventArgs e)
        {
            if (e.Status != SwitchStatus.On)
            {
                return;
            }
            if (e.IsButton)
            {
                PlaySFX("answer.wav");
            }
            else
            {
                PlaySFX("touch.wav");
            }
        }

#if BASS_AAC_WINDOWS
        /// <summary>Gets the full path of the bundled BASS_AAC library, because BASS does not search Unity's plugin folders.</summary>
        /// <returns>The library path in the project for the editor, or in the data folder for a player.</returns>
        internal static string GetWindowsAacPluginPath()
        {
#if UNITY_EDITOR
            const string directory = "Plugins/Un4seen.Bass/Windows/x64";
#elif UNITY_64
            const string directory = "Plugins/x86_64";
#else
            const string directory = "Plugins/x86";
#endif
            // The Windows loader expects backslashes, which GetFullPath produces.
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, directory, "bass_aac.dll"));
        }
#endif

#if UNITY_ANDROID || UNITY_IOS || UNITY_STANDALONE_WIN || UNITY_EDITOR
        /// <summary>Registers a decoder before opening memory and HTTP streams so it precedes system codecs.</summary>
        /// <param name="library">Bundled BASS decoder library name or path.</param>
        /// <returns>The owned registration handle, or zero if already registered or unavailable.</returns>
        internal static int RegisterDecoderPlugin(string library)
        {
            var plugin = Bass.PluginLoad(library);
            if (plugin == 0)
            {
                var error = Bass.LastError;
                if (error != Errors.Already)
                {
                    MajDebug.LogWarning("Audio", $"[Bass] Cannot register {System.IO.Path.GetFileName(library)} ({error}), using the default decoders.");
                }
            }
            return plugin;
        }
#endif

        private void Update()
        {
            if (!s_outputGainPending || Time.unscaledTimeAsDouble < _nextOutputGainRetry)
            {
                return;
            }
            _nextOutputGainRetry = Time.unscaledTimeAsDouble + 1;
            RefreshBassOutputGain();
        }

        private void OnDestroy()
        {
            GameManager.OnAppPause -= OnAppPause;
            var backend = MajEnv.SystemSettings.Audio.Backend;
            if (backend is SoundBackendOption.Wasapi or SoundBackendOption.Asio or SoundBackendOption.BassSimple)
            {
                foreach (var sample in SFXSamples)
                {
                    sample?.Dispose();
                }

#if UNITY_STANDALONE_WIN
                try
                {
                    if (backend == SoundBackendOption.Asio)
                    {
                        BassAsio.Stop();
                        BassAsio.Free();
                    }
                    else if (backend == SoundBackendOption.Wasapi)
                    {
                        BassWasapi.Stop();
                        BassWasapi.Free();
                    }
                }
                catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
                {
                    MajDebug.LogDebug("Audio", e.Message);
                }
#endif
                try
                {
                    bool restoreStreamVolume;
                    lock (s_outputGainLock)
                    {
                        s_bassOutputGain?.Dispose();
                        s_bassOutputGain = null;
                        s_bassDeviceOutputStream = 0;
                        restoreStreamVolume = s_outputGainPending;
                        s_outputGainPending = false;
                        s_bassOutputPaused = false;
                    }
                    if (BassGlobalMixer > 0)
                    {
                        Bass.StreamFree(BassGlobalMixer);
                    }
                    if (s_bassOutputMixer != 0)
                    {
                        Bass.StreamFree(s_bassOutputMixer);
                    }
                    Bass.Stop();
                    if (restoreStreamVolume)
                    {
                        Bass.GlobalStreamVolume = BassFullVolume;
                    }
                    Bass.Free();
#if BASS_AAC_PLUGIN
                    if (_aacPlugin != 0)
                    {
                        Bass.PluginFree(_aacPlugin);
                        _aacPlugin = 0;
                    }
#endif
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                    if (_opusPlugin != 0)
                    {
                        Bass.PluginFree(_opusPlugin);
                        _opusPlugin = 0;
                    }
#endif
                }
                catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
                {
                    MajDebug.LogDebug("Audio", e.Message);
                }
                BassGlobalMixer = 0;
                s_bassOutputMixer = 0;
            }
        }

        /// <summary>Follows application pause notifications on mobile BASS backends.</summary>
        /// <param name="sender">The game manager raising the notification.</param>
        /// <param name="isPaused">Whether the app is entering the background.</param>
        private void OnAppPause(object? sender, bool isPaused)
        {
#if UNITY_ANDROID || UNITY_IOS
            if (MajEnv.SystemSettings.Audio.Backend == SoundBackendOption.BassSimple)
            {
                SetBassOutputPaused(isPaused);
            }
#endif
        }

        /// <summary>Mutes mobile playback independently of output effect recovery.</summary>
        /// <param name="isPaused">Whether the app is entering the background.</param>
        private static void SetBassOutputPaused(bool isPaused)
        {
            if (!isPaused)
            {
                RefreshBassOutputGain();
            }
            lock (s_outputGainLock)
            {
                s_bassOutputPaused = isPaused;
                var volume = isPaused ? 0 : BassFullVolume;
                Bass.GlobalMusicVolume = volume;
                Bass.GlobalSampleVolume = volume;
                ApplyBassStreamVolume();
                MajDebug.LogDebug("Audio", $"[Bass] Playback paused: {isPaused}, result: {Bass.LastError}");
            }
        }

        /// <summary>Protects existing BassSimple streams without changing their individual gains during recovery.</summary>
        private static void ApplyBassStreamVolume()
        {
            var volume = BassFullVolume;
            if (s_bassOutputPaused)
            {
                volume = 0;
            }
            else if (s_outputGainPending)
            {
                var global = MajEnv.UserSettings.Volume.Global.Clamp(0, 1);
                volume = (int)Math.Round(global * BassFullVolume);
            }
            Bass.GlobalStreamVolume = volume;
        }

        /// <summary>Uses per-source volume if the initial device effect or a fixed mixer effect is unavailable.</summary>
        /// <param name="backend">The active BASS playback backend.</param>
        private static void ConfigureBassOutputGain(SoundBackendOption backend)
        {
            lock (s_outputGainLock)
            {
                if (!TryInstallBassOutputGain(backend, out var error))
                {
                    MajDebug.LogWarning("Audio", $"[Bass] Independent recording gain unavailable, using per-source volume: {error}");
                }
            }
        }

        /// <summary>Attaches the master effect while the caller holds the output gain lock.</summary>
        /// <param name="backend">The active BASS playback backend.</param>
        /// <param name="error">The reason the output stream or effect was unavailable, or null on success.</param>
        /// <returns>Whether the effect was installed.</returns>
        private static bool TryInstallBassOutputGain(SoundBackendOption backend, out string? error)
        {
            try
            {
                var channel = backend == SoundBackendOption.BassSimple ? GetBassDeviceOutputStream() : GetBassGlobalMixer();
                var volume = MajEnv.UserSettings.Volume.Global;
                s_bassOutputGain = new BassOutputGain(channel, volume);
                MajDebug.LogInfo("Audio", $"[Bass] Playback volume after recording taps: {volume:F3}");
                error = null;
                return true;
            }
            catch (InvalidOperationException exception)
            {
                error = exception.Message;
                return false;
            }
        }

        /// <summary>Restores playback gain when BASS has replaced its device stream after a format change.</summary>
        private static void RefreshBassOutputGain()
        {
            lock (s_outputGainLock)
            {
                if (s_bassOutputGain is not null)
                {
                    if (s_bassOutputGain.TrySet(MajEnv.UserSettings.Volume.Global))
                    {
                        return;
                    }
                    s_bassOutputGain.Dispose();
                    s_bassOutputGain = null;
                    var backend = MajEnv.SystemSettings.Audio.Backend;
                    if (backend != SoundBackendOption.BassSimple)
                    {
                        ConfigureBassOutputGain(backend);
                        return;
                    }
                    if (TryInstallBassOutputGain(backend, out _))
                    {
                        return;
                    }
                }
                else if (!s_outputGainPending)
                {
                    // Per-source volume was selected at startup, or the manager has shut down.
                    return;
                }

                // Retry once before the device mixes its first block. A longer outage needs
                // stream-wide attenuation because already playing tracks keep their source gains.
                var wasPending = s_outputGainPending;
                s_outputGainPending = !TryInstallBassOutputGain(SoundBackendOption.BassSimple, out var error);
                ApplyBassStreamVolume();
                if (s_outputGainPending && !wasPending)
                {
                    MajDebug.LogWarning("Audio", $"[Bass] Using stream volume until the playback effect can be restored: {error}");
                }
            }
        }

        /// <summary>Moves the playback volume to a new device stream when BASS has freed the current one.</summary>
        /// <param name="handle">The BASS sync handle.</param>
        /// <param name="channel">The freed device stream.</param>
        /// <param name="data">Unused for a free sync.</param>
        /// <param name="user">Unused callback context.</param>
        [MonoPInvokeCallback(typeof(SyncProcedure))]
        private static void OnOutputStreamFreed(int handle, int channel, int data, IntPtr user)
        {
            try
            {
                RefreshBassOutputGain();
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
        }

        public void ReadVolumeFromSettings()
        {
            RefreshBassOutputGain();
            var volume = MajEnv.UserSettings.Volume;
            foreach (var sample in SFXSamples)
            {
                if (sample is null || sample.IsEmpty)
                {
                    continue;
                }
                var vol = sample.SampleType switch
                {
                    SFXSampleType.Answer => volume.Answer,
                    SFXSampleType.Tap => volume.Tap,
                    SFXSampleType.Ex => volume.Ex,
                    SFXSampleType.Break => volume.Break,
                    SFXSampleType.Touch => volume.Touch,
                    SFXSampleType.Hanabi => volume.Hanabi,
                    SFXSampleType.BGM => volume.BGM,
                    SFXSampleType.Slide => volume.Slide,
                    SFXSampleType.Voice => volume.Voice,
                    _ => 1f
                };
                sample.SetVolume(vol);
            }
        }

        /// <summary>
        /// Wraps a loaded music sample in a pre-roll track so its stream can start before the chart reaches zero.
        /// </summary>
        /// <param name="sample">The loaded music sample.</param>
        /// <param name="preRollSeconds">The length of the leading silence in seconds.</param>
        /// <returns>
        /// The wrapped sample, or null when the backend is not a BASS backend, the track is not held in memory or the
        /// virtual track cannot be created. Callers keep the original sample in that case.
        /// </returns>
        internal static AudioSampleWrap? TryCreatePreRollMusic(AudioSampleWrap sample, double preRollSeconds)
        {
            if (sample is null || sample.IsEmpty || !(preRollSeconds > 0))
            {
                return null;
            }
            if (MajEnv.SystemSettings.Audio.Backend is SoundBackendOption.Unity)
            {
                return null;
            }
            (byte[]? encodedData, AudioLevel level) = sample switch
            {
                BassAudioSample bass => (bass.EncodedData, bass.Level),
                BassSimpleAudioSample simple => (simple.EncodedData, simple.Level),
                _ => (null, AudioLevel.Unmeasured),
            };
            if (encodedData is null)
            {
                MajDebug.LogWarning($"[PreRoll] The track is not held in memory: {sample.GetType().Name}");
                return null;
            }

            var format = sample.SourceFormat;
            var frameCountHint = format.IsValid && format.SampleRate > 0
                ? (long)Math.Round(sample.Length.TotalSeconds * format.SampleRate)
                : 0;
            var reader = BassPcmReader.TryCreate(encodedData, frameCountHint);
            if (reader is null)
            {
                return null;
            }

            AudioSampleWrap? playback = null;
            var created = false;
            try
            {
                var preRollFrames = (long)Math.Round(preRollSeconds * reader.SampleRate);
                var wav = new PreRollTrackWav(reader, preRollFrames);
                var useMixer = MajEnv.SystemSettings.Audio.Backend is SoundBackendOption.Asio or SoundBackendOption.Wasapi;
                playback = BassVirtualTrack.TryCreate(wav, useMixer, useMixer ? GetBassGlobalMixer() : 0,
                    sample.SupportsSpeedChange, level: level);
                if (playback is null)
                {
                    return null;
                }

                var wrapped = new PreRollAudioSample(sample, playback, wav.PreRollSeconds, wav)
                {
#if UNITY_ANDROID || UNITY_EDITOR
                    MusicReader = reader,
#endif
                };
                MajDebug.LogInfo("Audio", $"[PreRoll] Float32 music at {reader.SampleRate} Hz, " +
                    $"{reader.Channels} channels and {preRollFrames} silent frames");
                created = true;
                return wrapped;
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                return null;
            }
            finally
            {
                if (!created)
                {
                    playback?.Dispose();
                    reader.Dispose();
                }
            }
        }

        public AudioSampleWrap LoadMusic(string path, bool normalize = true, bool speedChange = false)
        {
            MajDebug.LogInfo($"Try creating channel from file: {path}");
            var backend = MajEnv.SystemSettings.Audio.Backend;
            if (FileSystem.File.Open(path).Exists)
            {
                AudioSampleWrap? sample;
                switch (backend)
                {
                    case SoundBackendOption.Unity:
                        sample = UnityAudioSample.Create($"file://{path}", gameObject);
                        break;
                    case SoundBackendOption.Asio:
                    case SoundBackendOption.Wasapi:
                        sample = BassAudioSample.Create(path, BassGlobalMixer, normalize, speedChange);
                        break;
                    case SoundBackendOption.BassSimple:
                        sample = BassSimpleAudioSample.Create(path, normalize, speedChange);
                        break;
                    default:
                        MajDebug.LogError("Backend not supported");
                        return AudioSampleWrap.Empty;
                }
                MajDebug.LogInfo("Channel created");
                return sample;
            }
            else
            {
                MajDebug.LogWarning(path + " dos not exists");
                return AudioSampleWrap.Empty;
            }
        }
        public AudioSampleWrap LoadMusicFromUri(Uri uri)
        {
            MajDebug.LogInfo($"Try creating channel from uri: {uri}");
            var backend = MajEnv.SystemSettings.Audio.Backend;
            AudioSampleWrap? sample;
            switch (backend)
            {
                case SoundBackendOption.Unity:
                    sample = UnityAudioSample.Create(uri.OriginalString, gameObject);
                    break;
                case SoundBackendOption.Asio:
                case SoundBackendOption.Wasapi:
                    sample = BassAudioSample.CreateFromUri(uri, BassGlobalMixer);
                    break;
                case SoundBackendOption.BassSimple:
                    sample = BassSimpleAudioSample.CreateFromUri(uri);
                    break;
                default:
                    MajDebug.LogError("Backend not supported");
                    return AudioSampleWrap.Empty;
            }
            MajDebug.LogInfo("Channel created");
            return sample;
        }
        public async UniTask<AudioSampleWrap> LoadMusicAsync(string path, bool normalize = true, bool speedChange = false)
        {
            MajDebug.LogInfo($"Try creating channel from file: {path}");
            await UniTask.SwitchToThreadPool();
            var backend = MajEnv.SystemSettings.Audio.Backend;
            if (FileSystem.File.Open(path).Exists)
            {
                AudioSampleWrap? sample;
                switch (backend)
                {
                    case SoundBackendOption.Unity:
                        await UniTask.SwitchToMainThread();
                        sample = await UnityAudioSample.CreateAsync($"file://{path}", gameObject);
                        break;
                    case SoundBackendOption.Asio:
                    case SoundBackendOption.Wasapi:
                        sample = await BassAudioSample.CreateAsync(path, BassGlobalMixer, normalize, speedChange);
                        break;
                    case SoundBackendOption.BassSimple:
                        sample = await BassSimpleAudioSample.CreateAsync(path, normalize, speedChange);
                        break;
                    default:
                        MajDebug.LogError("Backend not supported");
                        return AudioSampleWrap.Empty;
                }
                MajDebug.LogInfo("Channel created");
                return sample;
            }
            else
            {
                MajDebug.LogWarning(path + " dos not exists");
                return AudioSampleWrap.Empty;
            }
        }
        /// <summary>Creates a music sample that streams an online audio file with the configured audio backend.</summary>
        /// <param name="uri">The absolute HTTP or HTTPS address of the audio file.</param>
        /// <param name="token">Cancels the download and the channel creation; it does not affect the returned sample.</param>
        /// <returns>The created sample, or <see cref="AudioSampleWrap.Empty"/> when the backend is not supported.</returns>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        /// <exception cref="System.Net.Http.HttpRequestException">A BASS backend's request failed or returned an error status code.</exception>
        /// <exception cref="System.IO.IOException">A BASS backend's download failed before the format could be identified.</exception>
        /// <exception cref="BassException">BASS could not create the stream.</exception>
        public UniTask<AudioSampleWrap> LoadMusicFromUriAsync(Uri uri, CancellationToken token = default)
        {
            return LoadMusicFromSourceAsync(new DownloadSource(uri), token);
        }

        /// <summary>Streams a preview through the SDK for BASS or passes its URL to Unity's audio loader.</summary>
        /// <param name="source">The download source of the preview.</param>
        /// <param name="token">Cancels the request and the creation of the stream.</param>
        /// <returns>The preview sample, or an empty sample for an unsupported backend.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled loading.</exception>
        /// <exception cref="System.Net.Http.HttpRequestException">The server refused or failed the request.</exception>
        /// <exception cref="TimeoutException">The server did not respond in time.</exception>
        /// <exception cref="System.IO.IOException">The download failed while opening the audio stream.</exception>
        /// <exception cref="BassException">BASS could not open the audio stream.</exception>
        internal async UniTask<AudioSampleWrap> LoadMusicFromSourceAsync(DownloadSource source, CancellationToken token = default)
        {
            await UniTask.SwitchToThreadPool();
            token.ThrowIfCancellationRequested();
            var backend = MajEnv.SystemSettings.Audio.Backend;
            if (backend == SoundBackendOption.Unity)
            {
                await UniTask.SwitchToMainThread(token);
                return await UnityAudioSample.CreateAsync(source.Uri.OriginalString, gameObject);
            }
            if (backend is not (SoundBackendOption.Asio or SoundBackendOption.Wasapi or SoundBackendOption.BassSimple))
            {
                MajDebug.LogError("Audio", "Backend not supported");
                return AudioSampleWrap.Empty;
            }

            var displayUri = source.Uri.GetLeftPart(UriPartial.Path);
            var download = await source.OpenAsync(0, token).ConfigureAwait(false);
            if (download.Content is not { } content)
            {
                download.Dispose();
                throw new HttpException(displayUri, HttpErrorCode.Unsuccessful, download.StatusCode);
            }
            // BASS reads on demand. Its close callback releases the response after the last read.
            var file = new BassHttpFileSource(download, content, download.ContentLength ?? 0, displayUri);
            if (backend == SoundBackendOption.BassSimple)
            {
                return BassSimpleAudioSample.CreateFromHttpStream(file.CreateStream(BassFlags.Default, token));
            }
            return BassAudioSample.CreateFromHttpStream(file.CreateStream(BassFlags.Decode, token), BassGlobalMixer);
        }

        public AudioSampleWrap PlaySFX(string name, bool isLoop = false)
        {
            var psp = SFXSamples.FirstOrDefault(o => o.Name == name);
            if (psp is not null)
            {
                if (psp.SampleType == SFXSampleType.Voice)
                {
                    foreach (var voice in SFXSamples.FindAll(o => o.SampleType == SFXSampleType.Voice))
                    {
                        if (voice is not null)
                        {
                            voice.Stop();
                        }
                    }
                }
                psp.PlayOneShot();
                psp.IsLoop = isLoop;
                return psp;
            }
            else
            {
                MajDebug.LogError($"No such SFX\nName: {name}");
                return AudioSampleWrap.Empty;
            }
        }

        public AudioSampleWrap GetSFX(string name)
        {
            var psp = SFXSamples.FirstOrDefault(o => o.Name == name);
            if (psp is not null)
            {
                return psp;
            }
            else
            {
                return AudioSampleWrap.Empty;
            }
        }

        /// <summary>Builds the sample that plays the answer track of one chart.</summary>
        /// <param name="events">The answer onsets in output seconds.</param>
        /// <param name="format">The source format of the music sample the track follows.</param>
        /// <param name="durationSec">The length of the track in output seconds.</param>
        /// <param name="volume">The answer volume.</param>
        /// <param name="speedChange">Whether the music sample uses a tempo stream the track has to mirror.</param>
        /// <returns>The track sample, or null when the backend or the sounds cannot provide one.</returns>
        /// <remarks>
        /// The track content is rendered in output time, so it is never stretched by a playback speed modifier. A tempo stream
        /// is still created when the music uses one, so both samples carry the same processing latency.
        /// </remarks>
        internal async Task<AudioSampleWrap?> CreateAnswerTrackAsync(ReadOnlyMemory<AnswerSoundEvent> events,
                                                                     AudioTrackFormat format,
                                                                     double durationSec,
                                                                     float volume,
                                                                     bool speedChange,
                                                                     double preRollSeconds = 0)
        {
            if (events.Length == 0 || !format.IsValid || durationSec <= 0)
            {
                return null;
            }

            var normal = GetSFX("answer.wav");
            var mine = GetSFX("answer_mine.wav");
            if (normal is not IPcmSource normalSource || mine is not IPcmSource mineSource)
            {
                MajDebug.LogWarning("[AnswerTrack] The answer sounds cannot be decoded by the active backend");
                return null;
            }

            try
            {
                var normalPcm = await normalSource.DecodeInterleavedAsync(format.SampleRate, format.Channels);
                var minePcm = await mineSource.DecodeInterleavedAsync(format.SampleRate, format.Channels);
                if (normalPcm.Length == 0 || minePcm.Length == 0)
                {
                    MajDebug.LogWarning("[AnswerTrack] The answer sounds decoded to no samples");
                    return null;
                }

                var frames = (long)Math.Round(durationSec * format.SampleRate);
                var content = new AnswerTrackContent(
                    format.SampleRate,
                    format.Channels,
                    frames,
                    new AnswerSoundPcm(normalPcm, format.SampleRate, format.Channels),
                    new AnswerSoundPcm(minePcm, format.SampleRate, format.Channels),
                    events.Span.ToArray());

                var preRollFrames = (long)Math.Round(Math.Max(0, preRollSeconds) * format.SampleRate);
                var track = CreateAnswerTrack(content, speedChange, preRollFrames);
                if (track is null)
                {
                    MajDebug.LogWarning("[AnswerTrack] The active backend cannot play the answer track");
                    return null;
                }

                track.SetVolume(volume);
                if (preRollFrames > 0)
                {
                    // Report the music time domain so callers can seek the track by music seconds.
                    return new PreRollAudioSample(track, track, preRollSeconds, null, TimeSpan.FromSeconds(durationSec));
                }
                return track;
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                return null;
            }
        }

        AudioSampleWrap? CreateAnswerTrack(AnswerTrackContent content, bool speedChange, long preRollFrames)
        {
            switch (MajEnv.SystemSettings.Audio.Backend)
            {
                case SoundBackendOption.Asio:
                case SoundBackendOption.Wasapi:
                    return BassAnswerTrack.TryCreate(content, useMixer: true, GetBassGlobalMixer(), speedChange, preRollFrames);
                case SoundBackendOption.BassSimple:
                    return BassAnswerTrack.TryCreate(content, useMixer: false, 0, speedChange, preRollFrames);
                default:
                    return null;
            }
        }

        public void StopSFX(string name)
        {
            var psp = SFXSamples.FirstOrDefault(o => o.Name == name);
            if (psp is not null)
            {
                psp.Stop();
            }
            else
            {
                MajDebug.LogError($"No such SFX\nName: {name}");
            }
        }
        public void OpenAsioPannel()
        {
#if UNITY_STANDALONE_WIN
            if (MajEnv.SystemSettings.Audio.Backend == SoundBackendOption.Asio)
            {
                BassAsio.ControlPanel();
            }
#endif
        }
        /// <summary>Creates a recorder that captures the BASS mix before global playback volume.</summary>
        /// <remarks>
        /// WASAPI and ASIO capture the stereo bus before speaker routing and speaker volumes; BassSimple captures the device's final output mix.
        /// Every call returns an independent recorder with its own capture DSP, buffer, start/stop state, and output latency
        /// probe; recorders only share the observed output channel, which disposing a recorder never frees. The caller owns the
        /// returned recorder and must dispose it before this manager is destroyed.
        /// </remarks>
        /// <returns>A stopped recorder producing interleaved float samples at the output sample rate.</returns>
        /// <exception cref="NotSupportedException">The active backend is not a Bass backend, or the output uses 8-bit samples.</exception>
        /// <exception cref="InvalidOperationException">The Bass output has not been initialized or cannot accept a capture DSP or latency probe.</exception>
        public IAudioRecorder CreateAudioRecorder()
        {
            var backend = MajEnv.SystemSettings.Audio.Backend;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (backend == SoundBackendOption.BassSimple)
            {
                var stream = GetBassDeviceOutputStream();
                try
                {
                    return BassAudioRecorder.CreateForAndroidDevice(stream, AudioRecorderBufferSeconds);
                }
                catch (Exception error) when (error is DllNotFoundException || error is EntryPointNotFoundException
                    || error is BadImageFormatException)
                {
                    // An installation missing the device tap can still use the existing BASS DSP.
                    MajDebug.LogWarning("Audio", $"Native BASS capture unavailable, using the managed audio callback: {error.Message}");
                }
            }
#endif
            int outputChannel;
            BassOutputLatencyProbe latencyProbe;
            switch (backend)
            {
#if UNITY_STANDALONE_WIN
                case SoundBackendOption.Asio:
                    outputChannel = GetBassGlobalMixer();
                    latencyProbe = BassOutputLatencyProbe.CreateForAsio();
                    break;
                case SoundBackendOption.Wasapi:
                    outputChannel = GetBassGlobalMixer();
                    latencyProbe = BassOutputLatencyProbe.CreateForWasapi();
                    break;
#endif
                case SoundBackendOption.BassSimple:
                    outputChannel = GetBassDeviceOutputStream();
                    latencyProbe = BassOutputLatencyProbe.CreateForDeviceStream(outputChannel);
                    break;
                default:
                    throw new NotSupportedException($"Audio recording requires a Bass backend, but the active backend is {backend}.");
            }
            try
            {
                return new BassAudioRecorder(outputChannel, AudioRecorderBufferSeconds, latencyProbe);
            }
            catch
            {
                latencyProbe.Dispose();
                throw;
            }
        }
        /// <summary>Reports whether the selected BASS backend has a usable audio device and output path.</summary>
        /// <returns>Whether the backend has initialized a real output.</returns>
        internal static bool IsBassOutputReady()
        {
            try
            {
                switch (MajEnv.SystemSettings.Audio.Backend)
                {
#if UNITY_STANDALONE_WIN
                    case SoundBackendOption.Wasapi:
                        if (!BassWasapi.IsStarted || !BassWasapi.GetInfo(out var wasapi))
                        {
                            return false;
                        }
                        var hasWasapiOutput = wasapi.Frequency > 0 && wasapi.Channels > 0;
                        return hasWasapiOutput && BassGlobalMixer > 0 && Bass.ChannelGetInfo(BassGlobalMixer, out _);
                    case SoundBackendOption.Asio:
                        if (!BassAsio.IsStarted || !BassAsio.GetInfo(out var asio))
                        {
                            return false;
                        }
                        var hasAsioOutput = asio.Outputs > 0 && BassAsio.Rate > 0;
                        return hasAsioOutput && BassGlobalMixer > 0 && Bass.ChannelGetInfo(BassGlobalMixer, out _);
#endif
                    case SoundBackendOption.BassSimple:
                        var device = Bass.CurrentDevice;
                        if (device <= Bass.NoSoundDevice || !Bass.GetDeviceInfo(device, out var bassDevice))
                        {
                            return false;
                        }
                        var isDeviceReady = bassDevice.IsEnabled && bassDevice.IsInitialized;
                        return isDeviceReady && Bass.GetInfo(out _);
                    default:
                        return false;
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
        }

        /// <summary>Gets the audio currently buffered by the active output, in seconds.</summary>
        /// <returns>The output latency in seconds, or zero when the backend cannot report it.</returns>
        /// <remarks>
        /// WASAPI reports the bytes queued in its device buffer; ASIO reports the driver latency; BassSimple plays channels
        /// directly, so its channel position is already the position being heard.
        /// </remarks>
        internal static double GetOutputLatencySeconds()
        {
            try
            {
                switch (MajEnv.SystemSettings.Audio.Backend)
                {
#if UNITY_STANDALONE_WIN
                    case SoundBackendOption.Asio:
                        {
                            var samples = BassAsio.GetLatency(false);
                            var rate = BassAsio.Rate;
                            return samples > 0 && rate > 0 ? samples / rate : 0;
                        }
                    case SoundBackendOption.Wasapi:
                        {
                            var bytes = BassWasapi.GetData(IntPtr.Zero, (int)DataFlags.Available);
                            if (bytes <= 0 || !BassWasapi.GetInfo(out var info))
                            {
                                return 0;
                            }

                            var bytesPerSecond = (double)info.Frequency * info.Channels * sizeof(float);
                            return bytesPerSecond > 0 ? bytes / bytesPerSecond : 0;
                        }
#endif
                    default:
                        return 0;
                }
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>Gets the stereo bus that is routed to the WASAPI or ASIO device.</summary>
        /// <returns>The decoding mixer handle.</returns>
        /// <exception cref="InvalidOperationException">The mixer has not been created.</exception>
        private static int GetBassGlobalMixer()
        {
            if (BassGlobalMixer == -114514 || BassGlobalMixer == 0)
            {
                throw new InvalidOperationException("The Bass global mixer has not been initialized.");
            }
            return BassGlobalMixer;
        }
        /// <summary>Gets the stream representing the BassSimple device's final output mix, creating it on first use.</summary>
        /// <returns>The device output stream handle.</returns>
        /// <exception cref="InvalidOperationException">Bass cannot create or start the device output stream.</exception>
        private static int GetBassDeviceOutputStream()
        {
            // Recorder creation can race with BASS replacing the stream on its own thread.
            lock (s_outputGainLock)
            {
                if (s_bassDeviceOutputStream == 0 || !Bass.ChannelGetInfo(s_bassDeviceOutputStream, out _))
                {
                    s_bassDeviceOutputStream = CreateBassDeviceOutputStream();
                }
                return s_bassDeviceOutputStream;
            }
        }

        /// <summary>Starts the device mix and subscribes to the end of its lifetime.</summary>
        /// <returns>The shared stream owned by the BASS device.</returns>
        /// <exception cref="InvalidOperationException">BASS could not create or start the stream.</exception>
        private static int CreateBassDeviceOutputStream()
        {
            var stream = Bass.CreateStream(0, 0, BassFlags.Default, StreamProcedureType.Device);
            if (stream == 0)
            {
                throw new InvalidOperationException($"Cannot create the Bass device output stream: {Bass.LastError}");
            }
            if (Bass.ChannelIsActive(stream) != PlaybackState.Playing && !Bass.ChannelPlay(stream))
            {
                throw new InvalidOperationException($"Cannot start the Bass device output stream: {Bass.LastError}");
            }
            if (Bass.ChannelSetSync(stream, SyncFlags.Free, 0, s_outputStreamFreedProcedure) == 0)
            {
                MajDebug.LogWarning("Audio", $"[Bass] Cannot observe output format changes: {Bass.LastError}");
            }
            MajDebug.LogInfo("Audio", "[Bass] Created device output stream for playback volume and recording");
            return stream;
        }
        /// <summary>Generates <see cref="MixingMatrix"/> for a speaker layout from the channel volumes and the mono setting.</summary>
        /// <param name="chCount">The output channel count; other than 1, 2, 3, 4, 6 and 8, only the first two channels play.</param>
        private static void GenerateMixingMatrix(int chCount)
        {
            //        var matrix = new float[8, 2]
            //        {
            //// Input      L   R
            //            { 1f, 0f }, // LF
            //            { 0f, 1f }, // RF
            //            { 0f, 0f }, // Center
            //            { 0f, 0f }, // LFE
            //            { 0f, 0f }, // LR
            //            { 0f, 0f }, // RR
            //            { 0f, 0f }, // LR Center
            //            { 0f, 0f }, // RR Center
            //        };
            // 3 channels      left - front, right - front, center.
            // 4 channels      left - front, right - front, left - rear / side, right - rear / side.
            // 6 channels(5.1) left - front, right - front, center, LFE, left - rear / side, right - rear / side.
            // 8 channels(7.1) left - front, right - front, center, LFE, left - rear / side, right - rear / side, left - rear center, right - rear center.

            // LFE = left
            // Center = right

            float[,] matrix;

            var isForceMono = MajEnv.SystemSettings.Audio.ForceMono;
#if UNITY_ANDROID || UNITY_IOS
            var volumeSettings = new
            {
                FrontVolume = 1f,
                CenterAndLFEVolume = 1f,
                SideVolume = 1f,
                RearVolume = 1f
            };
#else
            var volumeSettings = MajEnv.SystemSettings.Audio.Channel;
#endif
            if (isForceMono)
            {
                switch (chCount)
                {
                    case 1:// Mono
                        matrix = new float[1, 2]
                        {
                            { 0.5f, 0.5f }
                        };
                        break;
                    case 2: // 2.0
                        matrix = new float[2, 2]
                        {
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f }
                        };
                        break;
                    case 3: // 3.0
                        matrix = new float[3, 2]
                        {
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                        };
                        break;
                    case 4: // 4.0
                        matrix = new float[4, 2]
                        {
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                        };
                        break;
                    case 6: // 5.1
                        matrix = new float[6, 2]
                        {
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                        };
                        break;
                    case 8: // 7.1
                        matrix = new float[8, 2]
                        {
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                            { 0.5f, 0.5f },
                        };
                        break;
                    default:
                        matrix = CreateFrontPairMatrix(chCount, 0.5f, 0.5f);
                        break;
                }
            }
            else
            {
                switch (chCount)
                {
                    case 1:// Mono
                        matrix = new float[1, 2]
                        {
                            { 0.5f, 0.5f }
                        };
                        break;
                    case 2: // 2.0
                        matrix = new float[2, 2]
                        {
                            { volumeSettings.FrontVolume, 0f },
                            { 0f, volumeSettings.FrontVolume }
                        };
                        break;
                    case 3: // 3.0
                        matrix = new float[3, 2]
                        {
                            { volumeSettings.FrontVolume, 0f },
                            { 0f, volumeSettings.FrontVolume },
                            { volumeSettings.CenterAndLFEVolume/2f, volumeSettings.CenterAndLFEVolume/2f },
                        };
                        break;
                    case 4: // 4.0
                        matrix = new float[4, 2]
                        {
                            { volumeSettings.FrontVolume, 0f },
                            { 0f, volumeSettings.FrontVolume },
                            { volumeSettings.RearVolume, 0f },
                            { 0f, volumeSettings.RearVolume },
                        };
                        break;
                    case 6: // 5.1
                        matrix = new float[6, 2]
                        {
                            { volumeSettings.FrontVolume, 0f },
                            { 0f, volumeSettings.FrontVolume },
                            { volumeSettings.CenterAndLFEVolume, 0f },
                            { 0f, volumeSettings.CenterAndLFEVolume },
                            { volumeSettings.SideVolume, 0f },
                            { 0f, volumeSettings.SideVolume }
                        };
                        break;
                    case 8: // 7.1
                        matrix = new float[8, 2]
                        {
                            { volumeSettings.FrontVolume, 0f },
                            { 0f, volumeSettings.FrontVolume },
                            { volumeSettings.CenterAndLFEVolume, 0f },
                            { 0f, volumeSettings.CenterAndLFEVolume },
                            { volumeSettings.SideVolume, 0f },
                            { 0f, volumeSettings.SideVolume },
                            { volumeSettings.RearVolume, 0f },
                            { 0f, volumeSettings.RearVolume },
                        };
                        break;
                    default:
                        matrix = CreateFrontPairMatrix(chCount, volumeSettings.FrontVolume, 0f);
                        break;
                }
            }


            MixingMatrix = matrix;
        }
        /// <summary>Creates a matrix that plays on the first two output channels and mutes the others.</summary>
        /// <param name="chCount">The output channel count.</param>
        /// <param name="sameSide">The level of each input on its own side.</param>
        /// <param name="otherSide">The level of each input on the opposite side.</param>
        /// <returns>A matrix with one row per output channel, and at least the first two rows.</returns>
        private static float[,] CreateFrontPairMatrix(int chCount, float sameSide, float otherSide)
        {
            var matrix = new float[Math.Max(chCount, 2), 2];
            matrix[0, 0] = sameSide;
            matrix[0, 1] = otherSide;
            matrix[1, 0] = otherSide;
            matrix[1, 1] = sameSide;
            return matrix;
        }
    }
}
