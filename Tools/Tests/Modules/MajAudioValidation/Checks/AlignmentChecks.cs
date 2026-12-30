using System;
using System.Runtime.InteropServices;
using MajAudioValidation.Support;
using MajdataPlay.IO;
using MajdataPlay.IO.OpenHarmony;

namespace MajAudioValidation.Checks
{
    /// <summary>Checks that music and answer sounds meet at the exact output frame.</summary>
    internal static class AlignmentChecks
    {
        /// <summary>The length of an answer sound, shorter than the distance of two onsets of the same sound.</summary>
        private const int ClipFrames = 1500;

        /// <summary>The length of the tracks.</summary>
        private const int TrackFrames = 96000;

        /// <summary>The silence before the tracks; no round number, so that a rounding error would show.</summary>
        private const int PreRollFrames = 12345;

        /// <summary>The largest difference between a float sample and the 16-bit sample that the renderer makes of it.</summary>
        private const float RendererTolerance = 4e-5f;

        /// <summary>The engine plays the same track that the renderer of the BASS backends produces.</summary>
        internal static void AnswerTrack()
        {
            var content = CreateContent(isRightOnly: false, delaySeconds: 0.0123);
            var expected = RenderReference(content);
            using var output = new OfflineOutput();
            using var track = OHAudioSample.CreateAnswerTrack(output.Engine, content, 0);
            Expect.Equal(TimeSpan.FromSeconds(2), track.Length, "The length");
            track.Play();
            var rendered = output.Render(TrackFrames + 480);
            for (var i = 0; i < expected.Length; i++)
            {
                Expect.True(Math.Abs(expected[i] - rendered[i]) < RendererTolerance, $"Frame {i / 2}: expected {expected[i]}, found {rendered[i]}");
            }
            Expect.True(!track.IsPlaying, "The track must end");

            track.SetVolume(0.5f);
            track.CurrentSec = 0.5;
            track.Play();
            rendered = output.Render(TrackFrames - 24000);
            for (var i = 0; i < rendered.Length; i++)
            {
                Expect.True(Math.Abs(expected[48000 + i] * 0.5f - rendered[i]) < RendererTolerance, $"Frame {i / 2} after a seek");
            }
        }

        /// <summary>Music and answers after a pre-roll, combined like the game does it.</summary>
        internal static void PreRoll()
        {
            foreach (var isSpeedChangeSupported in new[] { false, true })
            {
                VerifyPreRoll(isSpeedChangeSupported);
            }
        }

        /// <summary>Samples started in one group begin together, even when callbacks run between the commands.</summary>
        internal static void GroupStart()
        {
            using var output = new OfflineOutput();
            using var music = CreateLeftMusic(output, speedChange: false);
            using var answers = OHAudioSample.CreateAnswerTrack(output.Engine, CreateContent(isRightOnly: true, 0), 0);
            var expected = RenderReference(CreateContent(isRightOnly: true, 0));
            const int Start = 24000;
            using (new AudioGroupScope(output.Engine))
            {
                music.CurrentSec = Samples.Seconds(Start);
                music.Play();
                TestSignal.VerifySilence(output.Render(480), 0, 480, "Before the second start");
                using (new AudioGroupScope(output.Engine))
                {
                    answers.CurrentSec = Samples.Seconds(Start);
                }
                TestSignal.VerifySilence(output.Render(480), 0, 480, "After the inner group");
                answers.Play();
                Samples.VerifyPosition(Start, music, "A position that was just requested in a group");
            }
            var rendered = output.Render(48000);
            VerifyPair(rendered, 0, 48000, Start, expected, "After the group");
        }

        /// <summary>Samples paused in one group stop together.</summary>
        internal static void GroupStop()
        {
            using var output = new OfflineOutput();
            using var music = CreateLeftMusic(output, speedChange: false);
            using var other = Samples.CreateMusic(output, TrackFrames);
            using (new AudioGroupScope(output.Engine))
            {
                music.Play();
                other.Play();
            }
            output.Render(480);
            using (new AudioGroupScope(output.Engine))
            {
                music.Pause();
                output.Render(480);
                other.Pause();
            }
            output.Render(480);
            Samples.VerifyPosition(960, music, "The first paused sample");
            Samples.VerifyPosition(960, other, "The second paused sample");
        }

        /// <summary>Plays the music on the left and the answers on the right channel and compares both with their sources.</summary>
        /// <param name="isSpeedChangeSupported">Whether the music is loaded for speed changes, which stay unused.</param>
        private static void VerifyPreRoll(bool isSpeedChangeSupported)
        {
            const int Latency = 960;
            var silenceSeconds = Samples.Seconds(PreRollFrames);
            var content = CreateContent(isRightOnly: true, 0);
            var expected = RenderReference(content);
            using var output = new OfflineOutput(Latency);
            using var music = CreateLeftMusic(output, isSpeedChangeSupported);
            using var preRollMusic = new PreRollAudioSample(music, music.CreatePreRollPlayback(output.Engine, silenceSeconds)!, silenceSeconds);
            var track = OHAudioSample.CreateAnswerTrack(output.Engine, content, PreRollFrames);
            using var answers = new PreRollAudioSample(track, track, silenceSeconds, null, TimeSpan.FromSeconds(2));
            Expect.Equal(TimeSpan.FromSeconds(2), preRollMusic.Length, "The length of the music");
            Expect.Equal(isSpeedChangeSupported, preRollMusic.SupportsSpeedChange, "Whether the speed can change");

            using (new AudioGroupScope(output.Engine))
            {
                preRollMusic.CurrentSec = -silenceSeconds;
                preRollMusic.Play();
                answers.CurrentSec = -silenceSeconds;
                answers.Play();
            }
            var rendered = output.Render(PreRollFrames + 24000);
            TestSignal.VerifySilence(rendered, 0, PreRollFrames, "The pre-roll");
            VerifyPair(rendered, PreRollFrames, 24000, 0, expected, "After the pre-roll");
            Expect.Near(0.5, preRollMusic.CurrentSec, 1e-9, "The position of the music");
            Expect.Near(0.5, answers.CurrentSec, 1e-9, "The position of the answers");
            Expect.True(preRollMusic.TryGetHeardPosition(out var heard), "The heard position must be known");
            Expect.Near(0.5 - Samples.Seconds(Latency), heard, 1e-9, "The heard position");
            Expect.True(!music.IsPlaying && music.CurrentSec == 0, "The original sample must stay untouched");

            using (new AudioGroupScope(output.Engine))
            {
                preRollMusic.CurrentSec = 1;
                answers.CurrentSec = 1;
            }
            const int FadeFrames = 96;
            rendered = output.Render(24000);
            VerifyPair(rendered, FadeFrames, 24000 - FadeFrames, 48000 + FadeFrames, expected, "After a seek");
        }

        /// <summary>Compares the left channel with the signal and the right channel with an answer track.</summary>
        /// <param name="rendered">The interleaved stereo frames.</param>
        /// <param name="start">The rendered frame at which the comparison begins.</param>
        /// <param name="count">The number of frames to compare.</param>
        /// <param name="trackFrame">The frame of both tracks expected at <paramref name="start"/>.</param>
        /// <param name="answers">The frames of the answer track.</param>
        /// <param name="message">What is compared.</param>
        /// <exception cref="CheckFailedException">A sample differs.</exception>
        private static void VerifyPair(float[] rendered, int start, int count, int trackFrame, float[] answers, string message)
        {
            for (var i = 0; i < count; i++)
            {
                var left = rendered[(start + i) * 2];
                var right = rendered[(start + i) * 2 + 1];
                Expect.True(Math.Abs(TestSignal.At(trackFrame + i, 0) - left) < 1e-5f, $"{message}: music frame {trackFrame + i} is {left}");
                var isAnswer = Math.Abs(answers[(trackFrame + i) * 2 + 1] - right) < RendererTolerance;
                Expect.True(isAnswer, $"{message}: answer frame {trackFrame + i} is {right} instead of {answers[(trackFrame + i) * 2 + 1]}");
            }
        }

        /// <summary>Creates music that is silent on the right channel.</summary>
        /// <param name="output">The output that plays it.</param>
        /// <param name="speedChange">Whether the speed can be changed.</param>
        /// <returns>The sample.</returns>
        private static OHAudioSample CreateLeftMusic(OfflineOutput output, bool speedChange)
        {
            var file = WavFile.Create16Bit(48000, 2, TrackFrames, (frame, channel) => channel == 0 ? TestSignal.At(frame, 0) : 0);
            return OHAudioSample.Create(output.Engine, file, normalize: false, speedChange);
        }

        /// <summary>Creates an answer track of two sounds that overlap each other.</summary>
        /// <param name="isRightOnly">Whether the left channel stays silent.</param>
        /// <param name="delaySeconds">The delay of all sounds.</param>
        /// <returns>The track.</returns>
        private static AnswerTrackContent CreateContent(bool isRightOnly, double delaySeconds)
        {
            var events = new[]
            {
                new AnswerSoundEvent(-0.5, AnswerSoundKind.Normal),
                new AnswerSoundEvent(0.1, AnswerSoundKind.Normal),
                new AnswerSoundEvent(0.11, AnswerSoundKind.Mine),
                new AnswerSoundEvent(0.7000049, AnswerSoundKind.Normal),
                new AnswerSoundEvent(1.0 / 3, AnswerSoundKind.Mine),
                new AnswerSoundEvent(1.2, AnswerSoundKind.Normal),
                new AnswerSoundEvent(1.2, AnswerSoundKind.Mine),
                new AnswerSoundEvent(1.98, AnswerSoundKind.Normal),
                new AnswerSoundEvent(2.5, AnswerSoundKind.Mine),
            };
            Array.Sort(events, (left, right) => left.Time.CompareTo(right.Time));
            return new AnswerTrackContent(OfflineOutput.SampleRate, 2, TrackFrames, CreateSound(1000, isRightOnly),
                CreateSound(5000, isRightOnly), events, delaySeconds);
        }

        /// <summary>Creates an answer sound.</summary>
        /// <param name="signalFrame">The frame of the signal at which it starts, which tells sounds apart.</param>
        /// <param name="isRightOnly">Whether the left channel stays silent.</param>
        /// <returns>The sound.</returns>
        private static AnswerSoundPcm CreateSound(int signalFrame, bool isRightOnly)
        {
            var samples = new float[ClipFrames * 2];
            for (var i = 0; i < samples.Length; i++)
            {
                var isSilent = isRightOnly && i % 2 == 0;
                samples[i] = isSilent ? 0 : TestSignal.At(signalFrame + i / 2, i % 2);
            }
            return new AnswerSoundPcm(samples, OfflineOutput.SampleRate, 2);
        }

        /// <summary>Renders a track with the renderer of the BASS backends.</summary>
        /// <param name="content">The track.</param>
        /// <returns>The interleaved stereo frames.</returns>
        private static float[] RenderReference(AnswerTrackContent content)
        {
            var pcm = new short[TrackFrames * 2];
            new AnswerTrackRenderer(content).RenderPcm16(0, TrackFrames, MemoryMarshal.AsBytes(pcm.AsSpan()));
            return Array.ConvertAll(pcm, sample => sample / (float)short.MaxValue);
        }
    }
}
