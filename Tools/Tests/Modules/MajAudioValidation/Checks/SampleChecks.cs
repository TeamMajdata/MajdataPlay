using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MajAudioValidation.Support;
using MajdataPlay;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.IO.OpenHarmony;

namespace MajAudioValidation.Checks
{
    /// <summary>Checks that a sample behaves like those of the BASS backends.</summary>
    internal static class SampleChecks
    {
        /// <summary>The frames in which audio that is cut off fades out.</summary>
        private const int FadeFrames = 96;

        /// <summary>The frames in which a volume approaches its new value while something plays.</summary>
        private const int RampFrames = 240;

        /// <summary>The length of the played samples.</summary>
        private const int Frames = 24000;

        /// <summary>A sound effect, loaded from a file like the game's sounds.</summary>
        internal static void SoundEffect()
        {
            using var output = new OfflineOutput();
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(path, WavFile.CreateSignal(Frames));
                using var sample = OHAudioSample.Create(output.Engine, path, normalize: false, speedChange: false);
                using var other = OHAudioSample.CreateAsync(output.Engine, path, false, false).AsTask().GetAwaiter().GetResult();
                Expect.Equal(1f, sample.Volume, "The gain of a sound effect");
                Expect.Equal(sample.Length, other.Length, "The length of the asynchronously loaded sample");
                VerifyPlayback(output, sample, 1);
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>A music track, whose gain follows from its peak while the loudness is not normalized.</summary>
        internal static void Music()
        {
            MajEnv.UserSettings.Volume.LoudnessNormalization = false;
            using var output = new OfflineOutput();
            using var sample = Samples.CreateMusic(output, Frames);
            var peak = 0f;
            for (var frame = 0; frame < Frames; frame++)
            {
                peak = Math.Max(peak, Math.Max(Math.Abs(TestSignal.At(frame, 0)), Math.Abs(TestSignal.At(frame, 1))));
            }
            Expect.Near(1 / peak, sample.Volume, 1e-6, "The gain that brings the peak to full scale");
            VerifyPlayback(output, sample, sample.Volume);
            Expect.Equal(0, output.Engine.GetStatus().Starvations, "Starvations");
        }

        /// <summary>The limits of the volume, and its change while the sample plays.</summary>
        internal static void VolumeLimits()
        {
            using var output = new OfflineOutput();
            using var sample = Samples.CreateEffect(output, Frames);
            sample.Volume = 5;
            Expect.Equal(2f, sample.Volume, "The largest volume");
            sample.Play();
            TestSignal.Verify(output.Render(480), 0, 480, 0, 2, "At the largest volume");
            sample.SetVolume(0.5f);
            Expect.Equal(0.5f, sample.Volume, "A changed volume");
            TestSignal.Verify(output.Render(480), RampFrames, 480 - RampFrames, 480 + RampFrames, 0.5f, "At the changed volume");
            sample.Volume = -1;
            Expect.Equal(0f, sample.Volume, "The smallest volume");
            TestSignal.VerifySilence(output.Render(480), RampFrames, 480 - RampFrames, "At the smallest volume");
            Expect.True(sample.IsPlaying, "A silent sample must go on playing");
        }

        /// <summary>A loop without a gap, and its end.</summary>
        internal static void Loop()
        {
            const int Length = 1000;
            using var output = new OfflineOutput();
            using var sample = Samples.CreateEffect(output, Length);
            Expect.True(!sample.IsLoop, "A sample must not loop at first");
            sample.IsLoop = true;
            Expect.True(sample.IsLoop, "The loop must be reported");
            sample.Play();
            var rendered = output.Render(3 * Length);
            for (var round = 0; round < 3; round++)
            {
                TestSignal.Verify(rendered, round * Length, Length, 0, 1, $"Round {round}");
            }
            sample.IsLoop = false;
            output.Render(2 * Length);
            Expect.True(!sample.IsPlaying, "The sample must end once it does not loop");
        }

        /// <summary>The speed of samples that were loaded for it, and of others.</summary>
        internal static void Speed()
        {
            using var output = new OfflineOutput();
            using var effect = Samples.CreateEffect(output, Frames);
            effect.Speed = 2;
            Expect.Equal(1f, effect.Speed, "The speed of a sound effect");
            Expect.True(!effect.SupportsSpeedChange, "A sound effect must not support other speeds");

            var file = WavFile.Create16Bit(48000, 2, 96000, (frame, _) => 0.25f * MathF.Sin(2 * MathF.PI * 440 * frame / 48000));
            using var music = OHAudioSample.Create(output.Engine, file, normalize: false, speedChange: true);
            Expect.True(music.SupportsSpeedChange, "Music must support other speeds");
            music.Speed = 2;
            Expect.Equal(2f, music.Speed, "The changed speed");
            music.Play();
            output.Render(24000);
            Samples.VerifyPosition(48000, music, "The position after half a second at double speed");
            output.Render(26400);
            Expect.True(!music.IsPlaying, "Two seconds at double speed must end after one");
            Expect.Equal(TimeSpan.FromSeconds(2), music.Length, "The length does not depend on the speed");
        }

        /// <summary>The volume and the routing of the whole output.</summary>
        internal static void MasterVolumeAndMatrix()
        {
            using var output = new OfflineOutput();
            using var sample = Samples.CreateEffect(output, Frames);
            output.Engine.SetMasterVolume(0.5f);
            sample.Play();
            TestSignal.Verify(output.Render(480), 0, 480, 0, 0.5f, "At half the master volume");

            // Rows are outputs: the left one gets a quarter of the right input, the right one half of the left input.
            output.Engine.SetOutputMatrix(new[,] { { 0f, 0.25f }, { 0.5f, 0f } });
            // The library limits the volume to 1 and refuses what is no volume.
            output.Engine.SetMasterVolume(3);
            output.Engine.SetMasterVolume(float.NaN);
            Expect.Equal(1, MajDebug.Count("Warning Audio: [MajAudio] SetMasterVolume failed"), "Reports of the refused volume");
            output.Render(480);
            var rendered = output.Render(480);
            for (var frame = 0; frame < 480; frame++)
            {
                Expect.Near(TestSignal.At(960 + frame, 1) * 0.25f, rendered[frame * 2], 1e-6, "The left output");
                Expect.Near(TestSignal.At(960 + frame, 0) * 0.5f, rendered[frame * 2 + 1], 1e-6, "The right output");
            }
        }

        /// <summary>The position that is heard, which lags behind the mixed one by the output latency and stops with it.</summary>
        internal static void HeardPosition()
        {
            const int Latency = 960;
            using var output = new OfflineOutput(Latency);
            using var music = Samples.CreateMusic(output, Frames);
            output.Render(480);
            music.CurrentSec = 0.1;
            music.Play();
            output.Render(480);
            Expect.Near(0.1, Heard(music), 1e-9, "Before the start is heard");
            output.Render(2400);
            Samples.VerifyPosition(4800 + 2880, music, "The mixed position");
            Expect.Near(0.1 + Samples.Seconds(2880 - Latency), Heard(music), 1e-9, "While playing");
            music.Pause();
            output.Render(480);
            Expect.Near(0.1 + Samples.Seconds(2880 - Latency + 480), Heard(music), 1e-9, "Shortly after the pause");
            output.Render(4800);
            Expect.Near(0.1 + Samples.Seconds(2880), Heard(music), 1e-9, "Long after the pause");
        }

        /// <summary>No position is reported once the end has been heard, but until then, and again after a restart.</summary>
        internal static void HeardEnd()
        {
            const int Latency = 960;
            const int Remaining = 480;
            using var output = new OfflineOutput(Latency);
            using var music = Samples.CreateMusic(output, Frames);
            output.Render(480);
            music.CurrentSec = Samples.Seconds(Frames - Remaining);
            music.Play();
            output.Render(960);
            Expect.True(!music.IsPlaying, "The end has been mixed");
            Expect.True(music.TryGetHeardPosition(out _), "The end has not been heard yet");
            output.Render(4800);
            Expect.True(!music.TryGetHeardPosition(out _), "The end has been heard");
            music.CurrentSec = 0;
            music.Play();
            output.Render(4800);
            Expect.Near(Samples.Seconds(4800 - Latency), Heard(music), 1e-9, "After the restart");
        }

        /// <summary>The position reported until a start is heard equals the one read after the seek, although neither equals the request.</summary>
        internal static void StartPosition()
        {
            const int Latency = 960;
            using var output = new OfflineOutput(Latency);
            using var music = Samples.CreateMusic(output, Frames);
            output.Render(480);
            // The game's clock starts with the first position behind this one, so a rounding error would start it too early.
            foreach (var seconds in new[] { 0.1f / 3, 0.1f, 0.2f / 3, 0.123456f })
            {
                double start;
                using (new AudioGroupScope(output.Engine))
                {
                    music.CurrentSec = seconds;
                    start = music.CurrentSec;
                    music.Play();
                }
                Expect.Equal(start, Heard(music), $"Before the callback, at {seconds}");
                output.Render(Latency);
                Expect.Equal(start, Heard(music), $"Before the start is heard, at {seconds}");
                output.Render(240);
                Expect.Near(start + Samples.Seconds(240), Heard(music), 1e-9, $"After the start is heard, at {seconds}");
                music.Pause();
                output.Render(4800);
            }
        }

        /// <summary>Commands of a game in the background take effect when it returns.</summary>
        internal static void Suspended()
        {
            using var output = new OfflineOutput();
            using var sample = Samples.CreateEffect(output, Frames);
            output.Engine.SetSuspended(true);
            Expect.Equal(0, output.Engine.GetStatus().Running, "The output while suspended");
            sample.CurrentSec = 0.1;
            sample.Play();
            Expect.True(sample.IsPlaying, "A sample started while suspended must be playing");
            output.Engine.SetSuspended(false);
            Expect.Equal(1, output.Engine.GetStatus().Running, "The output after the suspension");
            TestSignal.Verify(output.Render(480), 0, 480, 4800, 1, "After the suspension");
        }

        /// <summary>A full command queue delays a start; only a queue that stays full loses it, which is reported as an error.</summary>
        internal static void FullQueue()
        {
            const int QueuedCommands = 2048;
            using var output = new OfflineOutput();
            using var filler = Samples.CreateEffect(output, Frames);
            using var sample = Samples.CreateEffect(output, Frames);
            output.Render(480);
            FillQueue(filler, QueuedCommands);
            var rendering = Task.Run(() =>
            {
                Thread.Sleep(50);
                return output.Render(480);
            });
            sample.Play();
            Expect.True(sample.IsPlaying, "The start must wait for space in the queue");
            rendering.Wait();
            TestSignal.Verify(output.Render(480), 0, 480, 0, 1, "The delayed start");
            Expect.Equal(0, MajDebug.Count("Error "), "Errors about a delayed start");

            FillQueue(filler, QueuedCommands);
            sample.Pause();
            Expect.Equal(1, MajDebug.Count("Error Audio: [MajAudio] Pause was lost"), "Errors about a lost pause");
            using (new AudioGroupScope(output.Engine))
            {
                sample.Pause();
            }
            Expect.Equal(1, MajDebug.Count("Error Audio: [MajAudio] EndGroup was lost"), "Errors about a lost group");
            MajDebug.Clear();
        }

        /// <summary>Fills the command queue with changes of a volume.</summary>
        /// <param name="sample">The silent sample whose volume changes.</param>
        /// <param name="commands">The number of commands.</param>
        private static void FillQueue(OHAudioSample sample, int commands)
        {
            for (var i = 0; i < commands; i++)
            {
                sample.Volume = i % 2 == 0 ? 0.5f : 1;
            }
        }

        /// <summary>Goes through starts, pauses, seeks and the end.</summary>
        /// <param name="output">The output.</param>
        /// <param name="sample">A sample with the identifying signal of <see cref="Frames"/> frames.</param>
        /// <param name="gain">The gain at which it plays.</param>
        private static void VerifyPlayback(OfflineOutput output, OHAudioSample sample, float gain)
        {
            Expect.True(!sample.IsEmpty && !sample.IsPlaying && sample.CanSeek, "A new sample must be stopped and able to seek");
            Expect.Equal(TimeSpan.FromSeconds(0.5), sample.Length, "The length");
            Expect.Equal(new AudioTrackFormat(48000, 2), sample.SourceFormat, "The format");
            TestSignal.VerifySilence(output.Render(480), 0, 480, "Before the start");

            sample.Play();
            Expect.True(sample.IsPlaying, "A started sample must play");
            TestSignal.Verify(output.Render(960), 0, 960, 0, gain, "After the start");
            Samples.VerifyPosition(960, sample, "After the start");

            sample.PlayOneShot();
            TestSignal.Verify(output.Render(960), FadeFrames, 960 - FadeFrames, FadeFrames, gain, "After the restart");

            sample.Pause();
            Expect.True(!sample.IsPlaying, "A paused sample must not play");
            TestSignal.VerifySilence(output.Render(480), FadeFrames, 480 - FadeFrames, "While paused");
            Samples.VerifyPosition(960, sample, "While paused");
            sample.Play();
            TestSignal.Verify(output.Render(480), 0, 480, 960, gain, "After the pause");

            sample.CurrentSec = 0.25;
            Samples.VerifyPosition(12000, sample, "Right after a seek");
            TestSignal.Verify(output.Render(480), FadeFrames, 480 - FadeFrames, 12000 + FadeFrames, gain, "After a seek");

            sample.Stop();
            Samples.VerifyPosition(0, sample, "Right after a stop");
            TestSignal.VerifySilence(output.Render(480), FadeFrames, 480 - FadeFrames, "After a stop");
            sample.CurrentSec = 0.5 - 0.01;
            sample.Play();
            var rendered = output.Render(960);
            TestSignal.Verify(rendered, 0, 480, Frames - 480, gain, "The end");
            TestSignal.VerifySilence(rendered, 480, 480, "After the end");
            Expect.True(!sample.IsPlaying, "A sample must stop at its end");

            sample.Play();
            TestSignal.Verify(output.Render(480), 0, 480, 0, gain, "The start after the end");
        }

        /// <summary>Reads the heard position.</summary>
        /// <param name="sample">The sample.</param>
        /// <returns>The position in seconds.</returns>
        /// <exception cref="CheckFailedException">The position is unknown.</exception>
        private static double Heard(OHAudioSample sample)
        {
            Expect.True(sample.TryGetHeardPosition(out var seconds), "The heard position must be known");
            return seconds;
        }
    }
}
