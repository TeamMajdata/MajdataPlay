#if GODOT_ANDROID || UNITY_EDITOR_WIN || UNITY_EDITOR_LINUX || (!UNITY_EDITOR && (UNITY_ANDROID || UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX))
#define BASS_AAC_AVAILABLE
#endif
#nullable enable
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using ManagedBass;
using ManagedBass.Aac;
using ManagedBass.Opus;
using System;

namespace MajdataPlay.Utils
{
    public static class BassHelper
    {
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR || GODOT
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
        public static int CreateStream(byte[] buffer, long offset, long length, BassFlags flags)
        {
            var format = 0;
            var decode = 0;

            for (; ; format++ )
            {
                decode = format switch
                {
                    0 => Bass.CreateStream(buffer, offset, length, flags),
                    1 => BassOpus.CreateStream(buffer, offset, length, flags),
#if GODOT_WINDOWS
                    2 when System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.Arm64
                        => BassAac.CreateStream(buffer, offset, length, flags),
#elif BASS_AAC_AVAILABLE
                    2 => BassAac.CreateStream(buffer, offset, length, flags),
#endif
                    _ => throw new ArgumentOutOfRangeException()
                };
                if (decode == 0)
                {
                    var lastError = Bass.LastError;
                    if (lastError == Errors.FileFormat)
                    {
                        continue;
                    }
                    else
                    {
                        MajDebug.LogError(Bass.LastError);
                        lastError.EnsureSuccessStatusCode();
                    }
                }
                else
                {
                    var channelInfo = Bass.ChannelGetInfo(decode);
                    MajDebug.LogDebug($"Decoded format: {channelInfo.ChannelType}");
                    break;
                }
            }
            return decode;
        }
        public static int CreateStream(IntPtr buffer, long offset, long length, BassFlags flags)
        {
            var format = 0;
            var decode = 0;

            for (; ; format++)
            {
                decode = format switch
                {
                    0 => Bass.CreateStream(buffer, offset, length, flags),
                    1 => BassOpus.CreateStream(buffer, offset, length, flags),
#if GODOT_WINDOWS
                    2 when System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.Arm64
                        => BassAac.CreateStream(buffer, offset, length, flags),
#elif BASS_AAC_AVAILABLE
                    2 => BassAac.CreateStream(buffer, offset, length, flags),
#endif
                    _ => throw new ArgumentOutOfRangeException()
                };
                if (decode == 0)
                {
                    var lastError = Bass.LastError;
                    MajDebug.LogError(Bass.LastError);
                    if (lastError == Errors.FileFormat)
                    {
                        continue;
                    }
                    else
                    {
                        lastError.EnsureSuccessStatusCode();
                    }
                }
                else
                {
                    break;
                }
            }
            return decode;
        }
    }
}