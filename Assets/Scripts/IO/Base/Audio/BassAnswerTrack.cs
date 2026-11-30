using MajdataPlay.Diagnostics;
using ManagedBass;
using ManagedBass.Fx;
using System;
#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Creates the BASS sample that plays a rendered answer track.</summary>
    internal static class BassAnswerTrack
    {
        /// <summary>Creates the answer track sample on the current BASS backend.</summary>
        /// <param name="content">The track content.</param>
        /// <param name="useMixer">Whether the sample must be mixed into the global mixer instead of playing on the device.</param>
        /// <param name="globalMixer">The global mixer; ignored when <paramref name="useMixer"/> is false.</param>
        /// <param name="tempo">Whether the track needs the tempo stream the music sample uses.</param>
        /// <returns>The sample, or null when BASS cannot create the track.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="content"/> is null.</exception>
        internal static AudioSampleWrap? TryCreate(AnswerTrackContent content, bool useMixer, int globalMixer, bool tempo)
        {
            if (content is null)
            {
                throw new ArgumentNullException(nameof(content));
            }

            AnswerTrackWav wav;
            try
            {
                wav = new AnswerTrackWav(new AnswerTrackRenderer(content));
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                return null;
            }

            var procedures = new VirtualWavFileProcedures(wav);
            var decode = Bass.CreateStream(StreamSystem.NoBuffer, BassFlags.Decode, procedures);
            if (decode == 0)
            {
                MajDebug.LogWarning($"[AnswerTrack] Cannot create the answer track stream: {Bass.LastError}");
                return null;
            }

            if (!tempo)
            {
                if (!useMixer)
                {
                    // BassSimple plays a non-decoding stream on the device; the decode stream stays available for PCM queries.
                    var playback = Bass.CreateStream(StreamSystem.NoBuffer, BassFlags.Default, new VirtualWavFileProcedures(wav));
                    if (playback == 0)
                    {
                        MajDebug.LogWarning($"[AnswerTrack] Cannot create the answer track playback stream: {Bass.LastError}");
                        Bass.StreamFree(decode);
                        return null;
                    }

                    try
                    {
                        Bass.ChannelSetAttribute(playback, ChannelAttribute.Buffer, 0);
                        return BassSimpleAudioSample.CreateFromStream(decode, playback, speedChange: false);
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
                    return BassAudioSample.CreateFromStream(decode, globalMixer, speedChange: false);
                }
                catch (Exception e)
                {
                    MajDebug.LogException(e);
                    Bass.StreamFree(decode);
                    return null;
                }
            }

            // The music sample is created from a tempo stream as well, so the answer track mirrors its processing latency.
            var flags = useMixer ? BassFlags.Decode | BassFlags.FxFreeSource : BassFlags.Default;
            var stream = BassFx.TempoCreate(decode, flags);
            if (stream == 0)
            {
                MajDebug.LogWarning($"[AnswerTrack] Cannot create the answer track tempo stream: {Bass.LastError}");
                Bass.StreamFree(decode);
                return null;
            }

            try
            {
                Bass.ChannelSetAttribute(stream, ChannelAttribute.Buffer, 0);
                return CreateSample(decode, stream, useMixer, globalMixer, speedChange: true);
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                // The tempo stream frees its source when it is freed on the mixer path.
                Bass.StreamFree(stream);
                return null;
            }
        }

        static AudioSampleWrap CreateSample(int decode, int stream, bool useMixer, int globalMixer, bool speedChange)
        {
            if (useMixer)
            {
                return BassAudioSample.CreateFromStream(stream, globalMixer, speedChange);
            }

            return BassSimpleAudioSample.CreateFromStream(decode, stream, speedChange);
        }
    }
}
