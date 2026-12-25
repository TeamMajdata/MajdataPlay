#nullable enable
using MajdataPlay.IO;
using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.Tests.GodotPlayerValidation
{
    /// <summary>Exercises the production cabinet pipe clients and scene controls in a separate Godot process.</summary>
    internal static class Program
    {
        /// <summary>Runs the physical input and light protocol test on the second player slot.</summary>
        /// <returns>A task that completes once both directions have been verified.</returns>
        /// <exception cref="InvalidOperationException">The player exited early or reported an error.</exception>
        private static async Task Main()
        {
            var player = Environment.GetEnvironmentVariable("MAJDATA_TEST_PLAYER");
            var standalone = !string.IsNullOrEmpty(player);
            var movie = Environment.GetEnvironmentVariable("MAJDATA_TEST_VIDEO") == "1";
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(standalone ? 420 : 35));
            var token = timeout.Token;
            using var buttons = CreatePipe("ButtonRing");
            using var sensors = CreatePipe("TouchPanel");
            using var lights = CreatePipe("Led");
            var connections = Task.WhenAll(buttons.WaitForConnectionAsync(token),
                sensors.WaitForConnectionAsync(token), lights.WaitForConnectionAsync(token));
            var engine = player ?? Environment.GetEnvironmentVariable("GODOT") ?? "godot";
            var test = Environment.CurrentDirectory + "/Tools/Tests/Modules/GodotPlayerValidation/run.gd";
            var start = new ProcessStartInfo(engine)
            {
                ArgumentList = { "--headless", "--max-fps", "120", "--path", "Godot",
                    "--script", test, "--", "--test-mode", "--cabinet" },
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            if (standalone)
            {
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MAJDATA_TEST_PROFILE")))
                {
                    throw new InvalidOperationException("An isolated test profile is required for the exported player.");
                }
                start.ArgumentList.Clear();
                var driver = OperatingSystem.IsMacOS() ? "CoreAudio" : "Dummy";
                var frames = movie ? "1600" : "6000";
                foreach (var argument in new[] { "--display-driver", "headless", "--audio-driver", driver,
                    "--debug-mute-audio", "--verbose", "--max-fps", "45", "--quit-after", frames })
                {
                    start.ArgumentList.Add(argument);
                }
                start.Environment.Remove("DOTNET_ROOT");
                start.Environment.Remove("DOTNET_ROOT_ARM64");
            }
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start Godot.");
            var errors = process.StandardError.ReadToEndAsync(token);
            var passed = false;
            var playerError = false;
            var started = false;
            var result = false;
            var clock = Stopwatch.StartNew();
            double previous = 0;
            var opening = 0;
            var sequence = new[] { 3, 2, 1, 0, 4, 5, 6, 7 };
            var ledCheck = Task.CompletedTask;
            try
            {
                while (await process.StandardOutput.ReadLineAsync(token) is { } line)
                {
                    Console.WriteLine(line);
                    playerError |= line.Contains("][E]", StringComparison.Ordinal);
                    if (standalone)
                    {
                        if (line.StartsWith("[Title] 1 songs", StringComparison.Ordinal))
                        {
                            await connections;
                            ledCheck = VerifyLightsAsync(lights, token);
                            await PulseAsync(buttons, 3, token);
                        }
                        else if (line == "[Scene] Login")
                        {
                            await PulseAsync(buttons, 4, token);
                        }
                        else if (movie && line.StartsWith("[List] EX-AID", StringComparison.Ordinal))
                        {
                            started = line.Contains("Expert 9+", StringComparison.Ordinal);
                            await Task.Delay(120, token);
                            await PulseAsync(buttons, started ? 3 : 0, token);
                        }
                        else if (movie && line.StartsWith("[Video] 640x640 h264", StringComparison.Ordinal))
                        {
                            passed = true;
                        }
                        else if (!movie && line.StartsWith("[List] MAJTITLE", StringComparison.Ordinal))
                        {
                            if (result)
                            {
                                passed = true;
                            }
                            else if (!started)
                            {
                                started = line.Contains("Easy 3", StringComparison.Ordinal);
                                await Task.Delay(120, token);
                                await PulseAsync(buttons, started ? 3 : 0, token);
                            }
                        }
                        else if (!movie && line.StartsWith("[AudioClock] ", StringComparison.Ordinal) && opening < sequence.Length)
                        {
                            // Anchor to the mixer itself. A virtual audio driver may drift from wall time.
                            var position = double.Parse(line.AsSpan("[AudioClock] ".Length), CultureInfo.InvariantCulture);
                            var span = position - previous;
                            previous = position;
                            var elapsed = clock.Elapsed.TotalSeconds;
                            clock.Restart();
                            var next = 0.04 + (opening + 1) * 8 * 60.0 / 130;
                            if (position >= 1 && next - position < 1.02 && span > 0)
                            {
                                var delay = (next - position) * elapsed / span;
                                if (delay > 0)
                                {
                                    await Task.Delay(TimeSpan.FromSeconds(delay), token);
                                }
                                await PulseAsync(buttons, sequence[opening++], token);
                            }
                        }
                        else if (line.StartsWith("[Result] MAJTITLE Easy ", StringComparison.Ordinal))
                        {
                            if (line.Contains("Miss=39 ", StringComparison.Ordinal) || !line.Contains("/117 ", StringComparison.Ordinal))
                            {
                                throw new InvalidOperationException("The exported player did not judge the scheduled inputs.");
                            }
                            result = true;
                            await Task.Delay(3300, token);
                            await PulseAsync(buttons, 3, token);
                        }
                        continue;
                    }
                    switch (line)
                    {
                        case "PIPE_READY":
                            await connections;
                            ledCheck = VerifyLightsAsync(lights, token);
                            await ReportAsync(sensors, (1UL << 17) | (1UL << 33), token);
                            break;
                        case "PIPE_TOUCH_SEEN":
                            await ReportAsync(sensors, 0, token);
                            await ReportAsync(buttons, (1UL << 8) | (1UL << 2), token);
                            break;
                        case "PIPE_BUTTON_SEEN":
                            await ReportAsync(buttons, 1UL << 8, token);
                            break;
                        case "PIPE_SENSORS_RETURNED":
                            await ReportAsync(buttons, 0, token);
                            await PulseAsync(buttons, 4, token);
                            break;
                        case "PIPE_TITLE_READY":
                            await PulseAsync(buttons, 3, token);
                            break;
                        case "PIPE_LOGIN_READY":
                            await PulseAsync(buttons, 4, token);
                            break;
                        case "PIPE_INPUT_PASSED":
                            passed = true;
                            break;
                    }
                }
                await process.WaitForExitAsync(token);
                var diagnostics = await errors;
                Console.Error.Write(diagnostics);
                playerError |= diagnostics.Contains("][E]", StringComparison.Ordinal);
                playerError |= diagnostics.Contains("ERROR:", StringComparison.Ordinal);
                if (!passed || process.ExitCode != 0 || playerError)
                {
                    throw new InvalidOperationException("The cabinet replay did not complete cleanly.");
                }
                await ledCheck;
                Console.WriteLine(standalone ? "GODOT_EXPORT_VALIDATION_PASSED" : "GODOT_CABINET_VALIDATION_PASSED");
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
        }

        /// <summary>Creates an isolated pipe restricted to the current user.</summary>
        /// <param name="name">The original device family's channel name.</param>
        /// <returns>The matching server side of the second cabinet slot.</returns>
        private static NamedPipeServerStream CreatePipe(string name)
        {
            return new NamedPipeServerStream($"MajdataPlay.IO.{name}.2P", PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        }

        /// <summary>Encodes a physical input report with the original packet writer.</summary>
        /// <param name="mask">The active channel bits in cabinet order.</param>
        /// <returns>The encoded report.</returns>
        private static byte[] Encode(ulong mask)
        {
            Span<byte> data = stackalloc byte[sizeof(ulong)];
            BinaryPrimitives.WriteUInt64LittleEndian(data, mask);
            var report = new PipePacket
            {
                Type = PipePacketType.Report,
                Length = sizeof(ulong),
                Payload = data
            };
            var bytes = new byte[PipePacket.PACKET_HEADER_LENGTH + data.Length];
            report.Write(bytes);
            return bytes;
        }

        /// <summary>Splits the packet inside its header to exercise reassembly.</summary>
        /// <param name="stream">Connected input channel.</param>
        /// <param name="mask">Physical input bits.</param>
        /// <param name="token">Replay deadline.</param>
        /// <returns>Completion of both writes.</returns>
        private static async Task ReportAsync(PipeStream stream, ulong mask, CancellationToken token)
        {
            var bytes = Encode(mask);
            await stream.WriteAsync(bytes.AsMemory(0, 4), token);
            await Task.Delay(20, token);
            await stream.WriteAsync(bytes.AsMemory(4), token);
        }

        /// <summary>Sends a press and release in a single transport write.</summary>
        /// <param name="stream">The button ring channel.</param>
        /// <param name="index">Zero-based cabinet button.</param>
        /// <param name="token">Replay deadline.</param>
        /// <returns>Completion of the coalesced write.</returns>
        private static async Task PulseAsync(PipeStream stream, int index, CancellationToken token)
        {
            var down = Encode(1UL << index);
            var up = Encode(0);
            var bytes = new byte[down.Length + up.Length];
            down.CopyTo(bytes, 0);
            up.CopyTo(bytes, down.Length);
            await stream.WriteAsync(bytes, token);
        }

        /// <summary>Checks the title and selection colors, including throttled differential reports.</summary>
        /// <param name="stream">The cabinet LED stream.</param>
        /// <param name="token">The validation deadline.</param>
        /// <returns>A task completing once the selection palette was received.</returns>
        /// <exception cref="InvalidOperationException">An output frame is malformed.</exception>
        private static async Task VerifyLightsAsync(PipeStream stream, CancellationToken token)
        {
            var header = new byte[PipePacket.PACKET_HEADER_LENGTH];
            var colors = new int[8];
            // The Easy selection wraps to Utage on button eight and advances to Basic on button one.
            var easy = new[] { 0x78d332, 0xffeb04, 0x0000ff, 0x00ff00, 0xff0000, 0x0000ff, 0xffeb04, 0xffa045 };
            var title = false;
            while (true)
            {
                await stream.ReadExactlyAsync(header, token);
                var size = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(5));
                if (BinaryPrimitives.ReadUInt16LittleEndian(header) != PipePacket.PACKET_FIXED_IDENTITY ||
                    size > 32 || size % 4 != 0)
                {
                    throw new InvalidOperationException("Malformed LED report.");
                }
                if (size == 0)
                {
                    continue;
                }
                var data = new byte[size];
                await stream.ReadExactlyAsync(data, token);
                for (var i = 0; i < size; i += 4)
                {
                    colors[data[i]] = (data[i + 1] << 16) | (data[i + 2] << 8) | data[i + 3];
                }
                title |= Array.TrueForAll(colors, value => value == 0xffffff);
                if (title && colors.AsSpan().SequenceEqual(easy))
                {
                    Console.WriteLine("PIPE_LED_PASSED");
                    return;
                }
            }
        }
    }
}
