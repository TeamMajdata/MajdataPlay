using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using MajAudioValidation.Support;
using MajdataPlay.IO;
using MajdataPlay.IO.OpenHarmony;

namespace MajAudioValidation.Checks
{
    /// <summary>Checks that disposal is safe in every order and from every thread.</summary>
    internal static class LifetimeChecks
    {
        /// <summary>The members of a disposed sample throw, except for those that need no native object.</summary>
        internal static void DisposedSample()
        {
            using var output = new OfflineOutput();
            var sample = Samples.CreateMusic(output, 48000);
            sample.Play();
            output.Render(480);
            sample.Dispose();
            sample.Dispose();
            sample.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Expect.Equal(TimeSpan.FromSeconds(1), sample.Length, "The length after the disposal");
            var calls = new Dictionary<string, Action>
            {
                [nameof(sample.Play)] = sample.Play,
                [nameof(sample.PlayOneShot)] = sample.PlayOneShot,
                [nameof(sample.Pause)] = sample.Pause,
                [nameof(sample.Stop)] = sample.Stop,
                [nameof(sample.SetVolume)] = () => sample.SetVolume(1),
                [nameof(sample.Volume)] = () => _ = sample.Volume,
                [nameof(sample.Speed)] = () => sample.Speed = 1,
                [nameof(sample.IsLoop)] = () => sample.IsLoop = true,
                [nameof(sample.IsPlaying)] = () => _ = sample.IsPlaying,
                [nameof(sample.CurrentSec)] = () => _ = sample.CurrentSec,
                [nameof(sample.SourceFormat)] = () => _ = sample.SourceFormat,
                [nameof(sample.TryGetHeardPosition)] = () => sample.TryGetHeardPosition(out _),
                [nameof(sample.DecodeMonoAsync)] = () => sample.DecodeMonoAsync(48000),
            };
            foreach (var (name, call) in calls)
            {
                Expect.Throws<ObjectDisposedException>(call, name);
            }
            output.Render(480);
            Expect.Equal(0, output.Engine.GetStatus().ActiveChannels, "Channels after the disposal");
        }

        /// <summary>Samples outlive the engine at the end of the game without failing.</summary>
        internal static void EngineReleasedFirst()
        {
            var output = new OfflineOutput();
            using var sample = Samples.CreateMusic(output, 48000);
            sample.Play();
            using (new AudioGroupScope(output.Engine))
            {
                output.Dispose();
                sample.Pause();
            }
            sample.Play();
            sample.Volume = 1;
            sample.CurrentSec = 1;
            sample.Stop();
            Expect.True(!sample.IsPlaying, "Nothing plays without an engine");
            Expect.True(!sample.TryGetHeardPosition(out _), "Nothing is heard without an engine");
            Expect.Equal(48000, sample.DecodeMonoAsync(48000).AsTask().GetAwaiter().GetResult().Length, "Decoding needs no engine");
            Expect.Throws<ObjectDisposedException>(() => Samples.CreateMusic(output, 480), "Loading without an engine");
        }

        /// <summary>Disposal while other threads use the sample and while another one renders without a pause, like a device.</summary>
        internal static void DisposalRaces()
        {
            const int Rounds = 300;
            using var output = new OfflineOutput(480);
            using var end = new CancellationTokenSource();
            var rendering = Task.Run(() =>
            {
                while (!end.IsCancellationRequested)
                {
                    output.Render(240);
                }
            });
            var random = new Random(1);
            for (var round = 0; round < Rounds; round++)
            {
                var sample = round % 2 == 0 ? Samples.CreateMusic(output, 4800) : Samples.CreateEffect(output, 4800);
                using var start = new Barrier(4);
                var users = new[]
                {
                    Task.Run(() => UseUntilDisposed(start, () =>
                    {
                        sample.Play();
                        sample.CurrentSec = 0.01;
                        sample.Pause();
                    })),
                    Task.Run(() => UseUntilDisposed(start, () =>
                    {
                        sample.TryGetHeardPosition(out _);
                        sample.Volume = (float)sample.CurrentSec;
                    })),
                    Task.Run(() => UseUntilDisposed(start, () => sample.DecodeMonoAsync(44100).AsTask().GetAwaiter().GetResult())),
                };
                start.SignalAndWait();
                Thread.SpinWait(random.Next(100000));
                sample.Dispose();
                Task.WaitAll(users);
            }
            end.Cancel();
            rendering.Wait();
            output.Render(480);
            Expect.Equal(0, output.Engine.GetStatus().ActiveChannels, "Channels after all disposals");
        }

        /// <summary>Cancellation and disposal at random moments of a download always close its connection.</summary>
        internal static void DownloadDisposalRaces()
        {
            const int Rounds = 200;
            using var output = new OfflineOutput();
            var file = DownloadChecks.CreateFloatSignal(20000);
            var random = new Random(2);
            var created = 0;
            for (var round = 0; round < Rounds; round++)
            {
                var body = new ScriptedStream(file, random.Next(0, file.Length));
                using var cancellation = new CancellationTokenSource();
                var delay = random.Next(100000);
                var cancel = Task.Run(() =>
                {
                    Thread.SpinWait(delay);
                    cancellation.Cancel();
                });
                try
                {
                    using var preview = DownloadChecks.Open(output, body, cancellation.Token);
                    preview.Play();
                    created++;
                }
                catch (OperationCanceledException)
                {
                    // Expected whenever the token was faster.
                }
                cancel.Wait();
                Expect.True(body.IsDisposed, $"Round {round} left its connection open");
            }
            var isMixed = created > 0 && created < Rounds;
            Expect.True(isMixed, $"The race always had the same winner: {created} of {Rounds} downloads were created");
        }

        /// <summary>Samples that are never disposed are released by the garbage collector.</summary>
        internal static void Finalizers()
        {
            using var output = new OfflineOutput();
            Abandon(output);
            output.Render(480);
            Expect.Equal(20, output.Engine.GetStatus().ActiveChannels, "Abandoned channels play until they are collected");
            GC.Collect();
            GC.WaitForPendingFinalizers();
            output.Render(4800);
            Expect.Equal(0, output.Engine.GetStatus().ActiveChannels, "Channels after the collection");
        }

        /// <summary>Starts samples and forgets them.</summary>
        /// <param name="output">The output that plays them.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Abandon(OfflineOutput output)
        {
            for (var i = 0; i < 20; i++)
            {
                var sample = i % 2 == 0 ? Samples.CreateMusic(output, 4800) : Samples.CreateEffect(output, 4800);
                sample.IsLoop = true;
                sample.Play();
            }
        }

        /// <summary>Repeats calls until the sample is disposed.</summary>
        /// <param name="start">Lets all threads begin together.</param>
        /// <param name="use">The calls.</param>
        private static void UseUntilDisposed(Barrier start, Action use)
        {
            start.SignalAndWait();
            try
            {
                while (true)
                {
                    use();
                }
            }
            catch (ObjectDisposedException)
            {
                // The only accepted way to learn about the disposal.
            }
        }
    }
}
