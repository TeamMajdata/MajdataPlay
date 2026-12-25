#if !UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Diagnostics;
using ManagedBass;
using ManagedBass.Fx;
using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Creates the BASS samples that play a virtual WAV file.</summary>
    internal static class BassVirtualTrack
    {
        /// <summary>Creates a sample that plays a virtual WAV source on the current BASS backend.</summary>
        /// <param name="source">The PCM source the virtual WAV file presents.</param>
        /// <param name="useMixer">Whether the sample must be mixed into the global mixer instead of playing on the device.</param>
        /// <param name="globalMixer">The global mixer; ignored when <paramref name="useMixer"/> is false.</param>
        /// <param name="tempo">Whether the sample needs the tempo stream the music sample uses.</param>
        /// <param name="preRollFrames">The number of silent frames to prepend to the source.</param>
        /// <param name="level">The measured level whose gain the sample applies; the default applies none.</param>
        /// <returns>The sample, or null when BASS cannot create the track.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
        internal static AudioSampleWrap? TryCreate(IWavPcmSource source, bool useMixer, int globalMixer, bool tempo,
            long preRollFrames = 0, AudioLevel level = default)
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            AnswerTrackWav wav;
            try
            {
                wav = new AnswerTrackWav(source, preRollFrames);
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                return null;
            }

            var procedures = new VirtualWavFileProcedures(wav);
            // Match the virtual file on both handles so BASS never requantizes music to PCM16.
            var sampleFlags = source.IsFloat ? BassFlags.Float : BassFlags.Default;
            var decode = Bass.CreateStream(StreamSystem.NoBuffer, BassFlags.Decode | sampleFlags, procedures);
            if (decode == 0)
            {
                MajDebug.LogWarning($"[VirtualTrack] Cannot create the virtual stream: {Bass.LastError}");
                return null;
            }

            if (!tempo)
            {
                if (!useMixer)
                {
                    // BassSimple plays a non-decoding stream on the device; the decode stream stays available for PCM queries.
                    var playback = Bass.CreateStream(StreamSystem.NoBuffer, sampleFlags, new VirtualWavFileProcedures(wav));
                    if (playback == 0)
                    {
                        MajDebug.LogWarning($"[VirtualTrack] Cannot create the virtual playback stream: {Bass.LastError}");
                        Bass.StreamFree(decode);
                        return null;
                    }

                    try
                    {
                        Bass.ChannelSetAttribute(playback, ChannelAttribute.Buffer, 0);
                        return BassSimpleAudioSample.CreateFromStream(decode, playback, speedChange: false, level: level);
                    }
                    catch (Exception e)
                    {
                        MajDebug.LogException(e);
                        Bass.StreamFree(playback);
                        Bass.StreamFree(decode);
                        return null;
                    }
                }

                try
                {
                    Bass.ChannelSetAttribute(decode, ChannelAttribute.Buffer, 0);
                    return BassAudioSample.CreateFromStream(decode, globalMixer, speedChange: false, level: level);
                }
                catch (Exception e)
                {
                    MajDebug.LogException(e);
                    Bass.StreamFree(decode);
                    return null;
                }
            }

            // The music sample is created from a tempo stream as well, so the virtual track mirrors its processing latency.
            var flags = useMixer ? BassFlags.Decode | BassFlags.FxFreeSource : BassFlags.Default;
            var stream = BassFx.TempoCreate(decode, flags | sampleFlags);
            if (stream == 0)
            {
                MajDebug.LogWarning($"[VirtualTrack] Cannot create the virtual tempo stream: {Bass.LastError}");
                Bass.StreamFree(decode);
                return null;
            }

            try
            {
                Bass.ChannelSetAttribute(stream, ChannelAttribute.Buffer, 0);
                if (useMixer)
                {
                    return BassAudioSample.CreateFromStream(stream, globalMixer, speedChange: true, level);
                }
                return BassSimpleAudioSample.CreateFromStream(decode, stream, speedChange: true, level);
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                // The tempo stream frees its source when it is freed on the mixer path.
                Bass.StreamFree(stream);
                if (!useMixer)
                {
                    Bass.StreamFree(decode);
                }
                return null;
            }
        }
    }
}
#endif
