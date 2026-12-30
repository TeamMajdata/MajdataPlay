#if !UNITY_OPENHARMONY || UNITY_EDITOR
#if UNITY_EDITOR_WIN || UNITY_EDITOR_LINUX || (!UNITY_EDITOR && (UNITY_ANDROID || UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX))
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
#if BASS_AAC_AVAILABLE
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
#if BASS_AAC_AVAILABLE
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
#endif
