#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using MajdataPlay.IO;
using MajdataPlay.IO.AndroidController;
using NUnit.Framework;
using UnityEngine;

namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Verifies the pure C# onii-mai codecs, the LED and ceiling state machines, and the generic Android USB profile,
    /// selection, plan, batch and driver contracts. The cases mirror Tools/Tests/Modules/IOValidation (GeneralProtocolChecks
    /// and AndroidUsbProfileChecks), which port the Java ProtocolTest, LedTest, LedOutputTest, Io4OutputTest,
    /// CeilingOutputTest, LightingHeartbeatTest and ControllerProfileRegistryTest; the lighting state machines run on a
    /// simulated millisecond clock, so no case sleeps.
    /// </summary>
    public class GeneralProtocolTests
    {
        /// <summary>Asserts one condition.</summary>
        /// <param name="condition">The condition.</param>
        /// <param name="message">The failure message.</param>
        private static void Check(bool condition, string message)
        {
            Assert.That(condition, Is.True, message);
        }

        /// <summary>Each of the 34 sensors decodes from a frame fed one byte at a time.</summary>
        [Test]
        public void OniimaiTouchEveryZone()
        {
            for (var zone = 0; zone < GeneralProtocol.TouchSensorCount; zone++)
            {
                var parser = new GeneralTouchStreamParser();
                var frames = new List<long>();
                foreach (var value in OniimaiFixtures.TouchFrame(1L << zone))
                {
                    var chunk = new ReadOnlySpan<byte>(new[] { value });
                    while (parser.TryRead(ref chunk, out var sensors))
                    {
                        frames.Add(sensors);
                    }
                }
                Check(frames.Count == 1 && frames[0] == 1L << zone, $"Touch serial zone {zone}");
            }
        }

        /// <summary>A frame split at every point, and frames concatenated in one chunk, decode in order.</summary>
        [Test]
        public void OniimaiTouchSplitsAndConcatenation()
        {
            var mask = (1L << 0) | (1L << 16) | (1L << 17) | (1L << 33) | (1L << 21);
            var packet = OniimaiFixtures.TouchFrame(mask);
            for (var split = 0; split <= packet.Length; split++)
            {
                var parser = new GeneralTouchStreamParser();
                var frames = OniimaiFixtures.ReadTouch(parser, packet.AsSpan(0, split));
                frames.AddRange(OniimaiFixtures.ReadTouch(parser, packet.AsSpan(split)));
                Check(frames.Count == 1 && frames[0] == mask, $"Touch frame split at {split}");
            }
            var stream = new List<byte>();
            stream.AddRange(OniimaiFixtures.TouchFrame(1));
            stream.AddRange(OniimaiFixtures.TouchFrame(0));
            stream.AddRange(OniimaiFixtures.TouchFrame(GeneralProtocol.TouchSensorMask));
            var all = OniimaiFixtures.ReadTouch(new GeneralTouchStreamParser(), stream.ToArray());
            Check(all.Count == 3 && all[0] == 1 && all[1] == 0 && all[2] == GeneralProtocol.TouchSensorMask,
                "Concatenated touch frames decode in order");
        }

        /// <summary>Malformed frames are rejected and the parser resynchronizes on the next start byte.</summary>
        [Test]
        public void OniimaiTouchMalformed()
        {
            var parser = new GeneralTouchStreamParser();
            var malformed = new byte[] { 40, 1, 2, 41, 40, 32, 0, 0, 0, 0, 0, 0, 41 };
            Check(OniimaiFixtures.ReadTouch(parser, malformed).Count == 0, "Malformed touch rejected");
            var tooLong = new byte[] { 40, 1, 0, 0, 0, 0, 0, 0, 0, 41 };
            Check(OniimaiFixtures.ReadTouch(parser, tooLong).Count == 0, "Eight touch body bytes are rejected");
            var resync = new List<byte> { 7, 41, 99, 40, 1, 2 };
            resync.AddRange(OniimaiFixtures.TouchFrame(1L << 5));
            var frames = OniimaiFixtures.ReadTouch(parser, resync.ToArray());
            Check(frames.Count == 1 && frames[0] == 1L << 5, "A start byte restarts a partial touch frame");
            var partial = new ReadOnlySpan<byte>(new byte[] { 40, 1, 0 });
            parser.TryRead(ref partial, out _);
            Check(parser.InFrame, "A started touch frame is pending");
            parser.Reset();
            Check(OniimaiFixtures.ReadTouch(parser, new byte[] { 0, 0, 0, 0, 41 }).Count == 0,
                "Reset discards a partial touch frame");
        }

        /// <summary>The published Mai2LED vectors.</summary>
        [Test]
        public void OniimaiLedVectors()
        {
            Check(OniimaiFixtures.Hex(GeneralProtocol.EncodeLedCommand(17, 0x31, new byte[] { 3, 255, 255, 255 }))
                == "E01101053103FFFFFF48", "Published Mai2LED single LED vector");
            Check(OniimaiFixtures.Hex(GeneralProtocol.EncodeLedCommand(17, 0x39, new byte[] { 0xD0, 0xD0, 255 }))
                == "E011010439D0CFD0CFFFEE", "Published Mai2LED escape vector");
            Check(OniimaiFixtures.Hex(GeneralProtocol.EncodeLedCommand(17, 0x3C, Array.Empty<byte>())) == "E01101013C4F",
                "Published LED update vector");
            Check(OniimaiFixtures.Same(GeneralProtocol.EncodeLedReply(17, 0xF0, 1, 1, new byte[] { 0xD0, 0xE0 }),
                OniimaiFixtures.Ack(17, 0xF0, 1, 1, new byte[] { 0xD0, 0xE0 })), "Reply encoder matches the independent ACK builder");
            Check(Throws<ArgumentOutOfRangeException>(() => GeneralProtocol.EncodeLedCommand(0, 0x31, Array.Empty<byte>())),
                "Node 0 is rejected");
            Check(Throws<ArgumentOutOfRangeException>(() => GeneralProtocol.EncodeLedCommand(17, 0x31, new byte[255])),
                "Payloads over 254 bytes are rejected");
            var longest = GeneralProtocol.EncodeLedCommand(255, 0xE0, Fill(254, 0xE0));
            Check(longest.Length <= GeneralProtocol.LedMaxEncodedLength, "The longest escaped command fits the bound");
        }

        /// <summary>Replies are validated across chunk boundaries: checksum, destination, escaping and payload.</summary>
        [Test]
        public void OniimaiLedReplyParsing()
        {
            var ack = new byte[] { 0xE0, 1, 17, 3, 1, 0x3C, 1, 0x53 };
            var parser = new GeneralLedReplyParser();
            var replies = new List<int>();
            foreach (var value in ack)
            {
                var chunk = new ReadOnlySpan<byte>(new[] { value });
                while (parser.TryRead(ref chunk, out var reply))
                {
                    replies.Add(reply.Command);
                    Check(reply.Source == 17 && reply.IsSuccess && parser.Payload.Length == 0, "LED ACK fields");
                }
            }
            Check(replies.Count == 1 && replies[0] == 0x3C, "LED ACK checksum");
            ack[7] = 0;
            var bad = new ReadOnlySpan<byte>(ack);
            Check(!parser.TryRead(ref bad, out _), "LED bad checksum rejected");
            var toNode = OniimaiFixtures.Ack(17, 0x3C, 1, 1, Array.Empty<byte>());
            var decoded = OniimaiFixtures.Decode(toNode);
            decoded[0] = 2;
            var misrouted = OniimaiFixtures.Encode(decoded.AsSpan(0, decoded.Length - 1).ToArray());
            var misroutedSpan = new ReadOnlySpan<byte>(misrouted);
            Check(!parser.TryRead(ref misroutedSpan, out _), "A reply to another destination is rejected");
            var escaped = OniimaiFixtures.Ack(17, 0xF0, 1, 1, new byte[] { 0xD0, 0xE0 });
            var noise = new List<byte> { 0x12, 0xD0 };
            noise.AddRange(OniimaiFixtures.Ack(18, 0xF0, 1, 1, new byte[] { 1 }));
            noise.AddRange(escaped);
            var stream = new ReadOnlySpan<byte>(noise.ToArray());
            var sources = new List<int>();
            byte[]? payload = null;
            while (parser.TryRead(ref stream, out var reply))
            {
                sources.Add(reply.Source);
                payload = parser.Payload.ToArray();
            }
            Check(sources.Count == 2 && sources[0] == 18 && sources[1] == 17 && payload is not null
                && OniimaiFixtures.Same(payload, new byte[] { 0xD0, 0xE0 }), "Escaped reply payloads decode after noise");
            var nak = new ReadOnlySpan<byte>(OniimaiFixtures.Ack(17, 0x31, 1, 4, Array.Empty<byte>()));
            Check(parser.TryRead(ref nak, out var refused) && !refused.IsSuccess && refused.Report == 4, "A NAK is a valid refused reply");
        }

        /// <summary>IO4 buttons are active low in bank 0, P1 is active high and independent, malformed reports are rejected.</summary>
        [Test]
        public void OniimaiIo4Buttons()
        {
            var io4 = OniimaiFixtures.Io4Report(0, false);
            Check(GeneralProtocol.TryDecodeIo4(io4, 0, out var buttons) && buttons == 0, "IO4 active-low idle");
            io4[29] &= unchecked((byte)~4);
            Check(GeneralProtocol.TryDecodeIo4(io4, 0, out buttons) && buttons == 1, "IO4 button 1");
            Check(!GeneralProtocol.TryDecodeIo4(new byte[16], 0, out buttons) && buttons == 0, "Unknown HID report not guessed");
            var wrongId = OniimaiFixtures.Io4Report(0, false);
            wrongId[0] = 2;
            Check(!GeneralProtocol.TryDecodeIo4(wrongId, 0, out _), "IO4 report ID 2 is rejected");
            io4 = OniimaiFixtures.Io4Report(0, false);
            Check(GeneralProtocol.TryDecodeIo4(io4, 0, out buttons) && (buttons & 256) == 0, "IO4 P1 idle");
            io4[29] |= 2;
            Check(GeneralProtocol.TryDecodeIo4(io4, 0, out buttons) && buttons == 256, "IO4 P1 active high independent of button bank");
            io4[29] &= unchecked((byte)~2);
            Check(GeneralProtocol.TryDecodeIo4(io4, 0, out buttons) && buttons == 0, "IO4 P1 release");
            io4[29] |= 64;
            Check(GeneralProtocol.TryDecodeIo4(io4, 0, out buttons) && (buttons & 256) == 0, "IO4 P2 is not P1");
            for (var i = 0; i < 8; i++)
            {
                Check(GeneralProtocol.TryDecodeIo4(OniimaiFixtures.Io4Report(1 << i, false), 0, out buttons) && buttons == 1 << i,
                    $"IO4 ring button {i + 1}");
            }
            Check(Throws<ArgumentOutOfRangeException>(() => GeneralProtocol.TryDecodeIo4(io4, 2, out _)), "IO4 bank 2 is rejected");
        }

        /// <summary>Game-to-physical lamp mapping, brightness rounding, the FET level and LED index validation.</summary>
        [Test]
        public void OniimaiLedMapping()
        {
            var colors = new[] { 0xFF0000, 0x00FF00, 0x0000FF, 0x123456, 0xD0E001, 0xFFFFFF, 0, 0xABCDEF, 0x805030 };
            var frame = new int[9];
            GeneralProtocol.MapRingFrame(colors, 100, 0, false, frame);
            Check(OniimaiFixtures.Same(frame.AsSpan(0, 8), colors.AsSpan(0, 8)), "default button ordering");
            foreach (var reverse in new[] { false, true })
            {
                for (var rotation = 0; rotation < 8; rotation++)
                {
                    GeneralProtocol.MapRingFrame(colors, 100, rotation, reverse, frame);
                    for (var i = 0; i < 8; i++)
                    {
                        var lamp = (((rotation + (reverse ? -i : i)) % 8) + 8) % 8;
                        Check(frame[lamp] == colors[i], "mapping bijection");
                    }
                }
            }
            GeneralProtocol.MapRingFrame(colors, 100, -9, false, frame);
            Check(frame[7] == colors[0], "negative rotations wrap");
            Check(GeneralProtocol.ScaleColor(0xFF8040, 50) == 0x804020, "rounded brightness");
            Check(GeneralProtocol.ScaleColor(0xFFFFFF, -1) == 0, "clamp dark");
            Check(GeneralProtocol.ScaleColor(0xABCDEF, 101) == 0xABCDEF, "clamp bright");
            GeneralProtocol.MapRingFrame(colors, 50, 0, false, frame);
            Check(frame[8] == 64, "ring luminance to FET");
            var payload = new byte[4];
            for (var i = 0; i < 32; i++)
            {
                GeneralProtocol.EncodeLedColor(i, 0xD0E0FF, payload);
                Check(payload[0] == i && payload[1] == 0xD0 && payload[2] == 0xE0 && payload[3] == 0xFF, "valid indices");
            }
            Check(Throws<ArgumentOutOfRangeException>(() => GeneralProtocol.EncodeLedColor(32, 0, new byte[4])), "invalid LED range");
            Check(GeneralProtocol.IsLedBoardIdentity(Encoding.ASCII.GetBytes("15070-04xx"))
                && !GeneralProtocol.IsLedBoardIdentity(Encoding.ASCII.GetBytes("15070-0"))
                && !GeneralProtocol.IsLedBoardIdentity(Encoding.ASCII.GetBytes("15070-05")), "LED board identity");
        }

        /// <summary>The IO4 ceiling report layout, following whowechina/mai_pico firmware/src/hid.c.</summary>
        [Test]
        public void OniimaiCeilingReport()
        {
            var frame = new byte[64];
            GeneralProtocol.EncodeCeilingReport(0x12D0E0, frame);
            Check(OniimaiFixtures.Same(frame.AsSpan(0, 10), new byte[] { 0x10, 0x41, 0xFC, 0, 0x12, 0x12, 0xD0, 0xD0, 0xE0, 0xE0 }),
                "published RGB report layout, both players, no CDC escaping");
            for (var i = 10; i < 64; i++)
            {
                Check(frame[i] == 0, $"reserved byte {i}");
            }
            var argb = new byte[64];
            GeneralProtocol.EncodeCeilingReport(unchecked((int)0xFF12D0E0), argb);
            Check(OniimaiFixtures.Same(frame, argb), "ARGB alpha ignored");
            var r = new byte[64];
            var g = new byte[64];
            var b = new byte[64];
            for (var value = 0; value < 256; value++)
            {
                GeneralProtocol.EncodeCeilingReport(value << 16, r);
                GeneralProtocol.EncodeCeilingReport(value << 8, g);
                GeneralProtocol.EncodeCeilingReport(value, b);
                Check(r[4] == value && r[5] == value && r[6] == 0 && r[8] == 0, $"red {value}");
                Check(g[6] == value && g[7] == value && g[4] == 0 && g[8] == 0, $"green {value}");
                Check(b[8] == value && b[9] == value && b[4] == 0 && b[6] == 0, $"blue {value}");
            }
            r[0] = 0;
            GeneralProtocol.EncodeCeilingReport(0, r);
            Check(r[0] == 0x10 && r[4] == 0, "a reused buffer is rewritten completely");
            Check(Throws<ArgumentException>(() => GeneralProtocol.EncodeCeilingReport(0, new byte[63])), "ceiling reports are 64 bytes");
        }

        /// <summary>The ceiling color is the rounded mean of the ring lamps, independent of the cabinet light.</summary>
        [Test]
        public void OniimaiCeilingMix()
        {
            var frame = new int[9];
            Array.Fill(frame, 0xFF0000);
            frame[8] = 0xFFFFFF;
            Check(GeneralProtocol.CeilingColor(frame) == 0xFF0000, "cabinet white does not wash out speaker RGB");
            for (var i = 4; i < 8; i++)
            {
                frame[i] = 0x0000FF;
            }
            Check(GeneralProtocol.CeilingColor(frame) == 0x800080, "equal red and blue lamps mix to purple");
            Array.Fill(frame, 0);
            frame[8] = 0xFFFFFF;
            Check(GeneralProtocol.CeilingColor(frame) == 0, "all button lamps off clears RGB independently of FET");
            Check(Throws<ArgumentException>(() => GeneralProtocol.CeilingColor(new int[8])), "ceiling mix needs nine colors");
        }

        /// <summary>The fixed terminal blackout carries the exact acknowledgement of every step.</summary>
        [Test]
        public void OniimaiTerminalBlackout()
        {
            var steps = GeneralProtocol.CreateTerminalBlackout(17, 0, false);
            Check(steps.Count == 9, "the ring blackout is eight lamps and the commit");
            for (var i = 0; i < 8; i++)
            {
                var body = OniimaiFixtures.Decode(steps[i].Packet);
                Check(body[3] == 0x31 && body[4] == i && body[5] == 0 && body[6] == 0 && body[7] == 0, $"blackout lamp {i}");
            }
            Check(OniimaiFixtures.Decode(steps[8].Packet)[3] == 0x3C, "blackout commit");
            var parser = new GeneralLedReplyParser();
            foreach (var step in steps)
            {
                Check(OniimaiFixtures.Same(step.ExpectedReply, OniimaiFixtures.Ack(17, step.Command, 1, 1, Array.Empty<byte>())),
                    "the expected blackout ACK is the complete success reply");
                var reply = new ReadOnlySpan<byte>(step.ExpectedReply);
                Check(parser.TryRead(ref reply, out var parsed) && parsed.IsSuccess && parsed.Command == step.Command
                    && parsed.Source == 17, "the expected blackout ACK parses");
            }
            var cabinet = GeneralProtocol.CreateTerminalBlackout(17, 0, true);
            var last = OniimaiFixtures.Decode(cabinet[9].Packet);
            Check(cabinet.Count == 10 && last[3] == 0x39 && last[4] == 0 && last[5] == 0 && last[6] == 0,
                "an enabled cabinet light is switched off last");
            Check(GeneralAndroidUsbDriver.CabinetLightEnabled, "the shipped profile drives the cabinet light");
            Check(Throws<ArgumentOutOfRangeException>(() => GeneralProtocol.CreateTerminalBlackout(17, 25, false)),
                "a ring base past 24 is rejected");
        }

        /// <summary>The open handshake ignores wrong nodes and commands, survives fragmentation and checks the identity.</summary>
        [Test]
        public void OniimaiLedSessionReplies()
        {
            var rig = new LedRig();
            rig.Transport.Responder = packet =>
            {
                if (packet[3] != 0xF0)
                {
                    return OniimaiFixtures.Ack(17, packet[3], 1, 1, Array.Empty<byte>());
                }
                var replies = new List<byte>();
                replies.AddRange(OniimaiFixtures.Ack(18, 0xF0, 1, 1, Encoding.ASCII.GetBytes("15070-04")));
                replies.AddRange(OniimaiFixtures.Ack(17, 0x31, 1, 1, new byte[] { 2 }));
                replies.AddRange(OniimaiFixtures.Ack(17, 0xF0, 1, 1, Encoding.ASCII.GetBytes("15070-04xx")));
                return replies.ToArray();
            };
            rig.Transport.Fragment = true;
            rig.Start();
            Check(OniimaiFixtures.Decode(rig.Transport.Packets[0])[3] == 0x7D, "the handshake enables replies first");
            rig.Run(1);
            Check(rig.Session.IsReady && !rig.Session.IsFailed, "fragmentation, escaping, wrong node and command ignored");

            var identity = new LedRig();
            identity.Transport.Responder = packet => OniimaiFixtures.Ack(17, packet[3], 1, 1, Encoding.ASCII.GetBytes("15070-05"));
            identity.Start();
            identity.Run(1);
            Check(identity.Session.IsFailed && !identity.Session.IsReady && identity.Transport.IsClosed(1),
                "an unsupported LED board fails the handshake and closes its handle");

            var nak = new LedRig();
            nak.Transport.Responder = packet => packet[3] == 0xF0
                ? OniimaiFixtures.Ack(17, 0xF0, 1, 1, Encoding.ASCII.GetBytes("15070-04"))
                : OniimaiFixtures.Ack(17, packet[3], 1, 4, Array.Empty<byte>());
            nak.Producer = new int[9];
            nak.Start();
            nak.Run(1);
            Check(nak.Session.IsFailed && nak.Transport.IsClosed(1), "NAK closes LED channel");

            var broken = new LedRig();
            broken.Transport.Silent = true;
            broken.Start();
            broken.Session.ReadFailed(broken.Transport.Handle, broken.Now);
            Check(broken.Session.IsFailed && broken.Transport.IsClosed(1), "reader failure interrupts request");
            broken.Session.ReadFailed(1, broken.Now);
            Check(broken.Transport.Opens == 1, "a failure of a retired handle is ignored");

            var unopened = new LedRig();
            unopened.Transport.FailOpen = true;
            unopened.Start();
            Check(unopened.Session.IsFailed && unopened.Session.IsRunning, "a port that cannot open schedules a retry");
        }

        /// <summary>Every command waits 700 ms; a timeout poisons the handle and a late ACK cannot revive it.</summary>
        [Test]
        public void OniimaiLedSessionTimeouts()
        {
            var rig = new LedRig();
            rig.Transport.Silent = true;
            rig.Start();
            rig.Run(699);
            Check(!rig.Session.IsFailed, "a pending request waits for its deadline");
            rig.Run(1);
            Check(rig.Session.IsFailed && rig.Transport.IsClosed(1), "timeout poisons LED channel");
            rig.Session.Receive(1, OniimaiFixtures.Ack(17, 0xF0, 1, 1, Encoding.ASCII.GetBytes("15070-04")), rig.Now);
            Check(rig.Session.IsFailed && !rig.Session.IsReady, "late ACK cannot revive closed channel");

            var stopping = new LedRig();
            stopping.Transport.Silent = true;
            stopping.Start();
            stopping.Session.Stop(stopping.Now);
            Check(!stopping.Session.IsRunning && !stopping.Session.IsReady, "stop during the handshake disables the session");
            stopping.Run(800);
            Check(stopping.Transport.IsClosed(1) && stopping.Transport.Opens == 1 && !stopping.Session.IsFailed,
                "a stop wakes the pending request without a retry");
        }

        /// <summary>The LED worker lifecycle of the Java LedOutputTest, on a simulated clock.</summary>
        [Test]
        public void OniimaiLedSessionLifecycle()
        {
            var rig = new LedRig();
            var frame = new[] { 0xFF0000, 0x00FF00, 0x0000FF, 0x123456, 0xD0E001, 0xABCDEF, 0x567890, 0xFFFFFF, 0x808080 };
            rig.Producer = frame;
            rig.ProducerPeriod = 100;
            rig.Session.Configure(100, 0, false, false);
            rig.Start();
            Check(rig.RunUntil(() => rig.Session.SentFrames >= 1), "initial complete frame acknowledged");
            Check(rig.Rgb(0) == 0xFF0000 && rig.Rgb(7) == 0xFFFFFF, "game RGB to physical endpoints");
            var n = rig.Transport.Packets.Count;
            rig.Run(130);
            Check(rig.Transport.Packets.Count == n, "static frames are not queued repeatedly");
            rig.Session.Configure(50, 1, true, true);
            Check(rig.RunUntil(() => rig.Rgb(1) == 0x800000), "live brightness and mapping");
            Check(rig.RunUntil(() => rig.Last(0x39) is not null), "optional ring command");
            rig.Session.Configure(50, 1, true, false);
            Check(rig.RunUntil(() => rig.Last(0x39)![4] == 0), "ring OFF clears previously enabled FET");
            rig.Session.SetForeground(false);
            Check(rig.RunUntil(() => rig.Rgb(0) == 0 && rig.Rgb(7) == 0), "pause clears both ends");
            rig.Session.SetForeground(true);
            Check(rig.RunUntil(() => rig.Rgb(1) == 0x800000), "resume restores game colors");
            var handle = rig.Transport.Handle;
            rig.Session.Stop(rig.Now);
            Check(rig.RunUntil(() => rig.Transport.IsClosed(handle)), "stop closes LED handle");
            Check(rig.Rgb(0) == 0 && rig.Rgb(7) == 0, "stop clears lamps");

            rig.Transport.Silent = true;
            var attempts = rig.Transport.Opens;
            rig.Start();
            Check(rig.RunUntil(() => rig.Session.IsFailed), "handshake timeout schedules retry");
            Check(rig.Session.IsRunning, "enabled session retained while reconnecting");
            Check(rig.RunUntil(() => rig.Transport.Opens >= attempts + 2), "repeated failure retries with backoff");
            rig.Transport.Silent = false;
            Check(rig.RunUntil(() => !rig.Session.IsFailed && rig.Rgb(1) == 0x800000),
                "automatic handshake recovery without settings refresh");

            var old = rig.Transport.Handle;
            var before = rig.Transport.Opens;
            rig.Transport.Silent = true;
            frame[1] = 0x112233;
            Check(rig.RunUntil(() => rig.Session.IsFailed), "mid-game write timeout schedules LED-only recovery");
            Check(rig.Transport.IsClosed(old), "failed handle is closed before retry");
            rig.Session.SetForeground(false);
            rig.Transport.Silent = false;
            rig.Run(1300);
            Check(rig.Transport.Opens == before, "background pauses retries without touching USB");
            var reopened = before + 1;
            rig.Session.SetForeground(true);
            Check(rig.RunUntil(() => !rig.Session.IsFailed && rig.Transport.Opens == reopened),
                "foreground resumes pending retry automatically");
            Check(rig.Transport.Opens == before + 1, "one replacement session only");
            Check(rig.RunUntil(() => rig.Rgb(1) == 0x800000 && rig.Rgb(0) == GeneralProtocol.ScaleColor(0x112233, 50)),
                "recovery sends latest full game frame");

            rig.Transport.Silent = true;
            frame[2] = 0x445566;
            Check(rig.RunUntil(() => rig.Session.IsFailed), "prepare pending retry for stop");
            before = rig.Transport.Opens;
            rig.Session.Stop(rig.Now);
            rig.Run(1300);
            Check(!rig.Session.IsRunning && rig.Transport.Opens == before, "OFF cancels retry without reopening handle");
            rig.Transport.Silent = false;
            rig.Start();
            Check(rig.RunUntil(() => rig.Session.IsRunning && !rig.Session.IsFailed && rig.Session.SentFrames >= 1),
                "explicit restart after cancelled retry");

            rig.Transport.Silent = true;
            frame[3] = 0x778899;
            Check(rig.RunUntil(() => rig.Session.IsFailed), "prepare pending retry for destroy");
            before = rig.Transport.Opens;
            rig.Session.Destroy(rig.Now);
            rig.Run(1300);
            Check(rig.Transport.Opens == before, "destroy cancels pending retry");
            Check(rig.Transport.IsClosed(rig.Transport.Handle), "destroy closes worker-owned handle");
            rig.Start();
            Check(!rig.Session.IsRunning && rig.Transport.Opens == before, "a destroyed session never starts again");

            var backoff = new LedRig();
            backoff.Transport.FailOpen = true;
            backoff.Start();
            var times = new List<long>();
            var opens = backoff.Transport.OpenAttempts;
            for (var i = 0; i < 6; i++)
            {
                backoff.RunUntil(() => backoff.Transport.OpenAttempts > opens, 20000);
                opens = backoff.Transport.OpenAttempts;
                times.Add(backoff.Now);
            }
            Check(times[1] - times[0] == 2000 && times[2] - times[1] == 4000 && times[3] - times[2] == 8000
                && times[4] - times[3] == 8000, "reopening backs off 1, 2, 4, then 8 seconds");
        }

        /// <summary>The 33 ms cadence, the 2 s health query, the 1 s freshness and the acknowledged ordering.</summary>
        [Test]
        public void OniimaiLedSessionCadence()
        {
            var rig = new LedRig();
            var frame = new int[9];
            rig.Start();
            rig.Run(1);
            var sentBefore = rig.Session.SentFrames;
            var commits = new List<long>();
            for (var i = 0; i < 300; i++)
            {
                frame[0] = i;
                rig.Session.SubmitFrame(frame, rig.Now);
                var count = rig.Transport.Packets.Count;
                rig.Run(1);
                for (var p = count; p < rig.Transport.Packets.Count; p++)
                {
                    if (OniimaiFixtures.Decode(rig.Transport.Packets[p])[3] == 0x3C)
                    {
                        commits.Add(rig.Transport.Times[p]);
                    }
                }
            }
            var spaced = commits.Count > 5;
            for (var i = 1; i < commits.Count; i++)
            {
                spaced &= commits[i] - commits[i - 1] >= GeneralLedSession.FrameIntervalMs;
            }
            Check(spaced, "renders follow the 33 ms cadence");
            Check(rig.Session.SentFrames - sentBefore == commits.Count, "each acknowledged commit counts one frame");

            var ordered = new LedRig();
            ordered.Producer = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 0 };
            ordered.ProducerPeriod = 400;
            ordered.Start();
            ordered.Run(1);
            var commands = new List<int>();
            foreach (var packet in ordered.Transport.Packets)
            {
                commands.Add(OniimaiFixtures.Decode(packet)[3]);
            }
            Check(commands.Count == 12 && commands[0] == 0x7D && commands[1] == 0xF0 && commands[10] == 0x3C
                && commands[11] == 0xF0, "the handshake, eight lamps, the commit, then the health query, in order");
            var lamps = 0;
            for (var i = 2; i < 10 && i < ordered.Transport.Packets.Count; i++)
            {
                var body = OniimaiFixtures.Decode(ordered.Transport.Packets[i]);
                lamps |= body[3] == 0x31 ? 1 << body[4] : 0;
            }
            Check(lamps == 0xFF, "each lamp is written once for one frame");

            var probe = new LedRig();
            probe.Producer = new int[9];
            probe.ProducerPeriod = 400;
            probe.Start();
            probe.Run(6100);
            var probes = new List<long>();
            for (var i = 0; i < probe.Transport.Packets.Count; i++)
            {
                if (OniimaiFixtures.Decode(probe.Transport.Packets[i])[3] == 0xF0)
                {
                    probes.Add(probe.Transport.Times[i]);
                }
            }
            var interval = probes.Count >= 4;
            for (var i = 2; i < probes.Count; i++)
            {
                interval &= probes[i] - probes[i - 1] >= GeneralLedSession.HealthProbeIntervalMs
                    && probes[i] - probes[i - 1] < GeneralLedSession.HealthProbeIntervalMs + 40;
            }
            Check(interval, "a healthy board is queried every 2 s");

            var stale = new LedRig();
            var lit = new[] { 0x204080, 0x204080, 0x204080, 0x204080, 0x204080, 0x204080, 0x204080, 0x204080, 0 };
            stale.Start();
            stale.Run(1);
            stale.Session.SubmitFrame(lit, stale.Now);
            var submitted = stale.Now;
            stale.Run(40);
            Check(stale.Rgb(0) == 0x204080, "a fresh frame is lit");
            Check(stale.RunUntil(() => stale.Rgb(0) == 0) && stale.Now - submitted >= GeneralLedSession.FreshnessMs
                && stale.Now - submitted < GeneralLedSession.FreshnessMs + 40, "an unrenewed frame goes dark after one second");
        }

        /// <summary>The ceiling worker lifecycle of the Java CeilingOutputTest, on a simulated clock.</summary>
        [Test]
        public void OniimaiCeilingLifecycle()
        {
            var frame = new int[9];
            Array.Fill(frame, 0x204080);
            var rig = new CeilingRig { Producer = frame, ProducerPeriod = 100 };
            rig.Output.Configure(true, 50);
            Check(rig.RunUntil(() => rig.Transport.Rgb == 0x102040), "game colour + brightness reaches IO4");
            var n = rig.Transport.Writes;
            rig.Run(140);
            Check(n == rig.Transport.Writes, "unchanged colours not resent");
            rig.Output.SetForeground(false);
            Check(rig.RunUntil(() => rig.Transport.Rgb == 0), "background clears speaker");
            rig.Output.SetForeground(true);
            Check(rig.RunUntil(() => rig.Transport.Rgb == 0x102040), "foreground restores latest colour");
            rig.Output.Configure(false, 50);
            Check(rig.RunUntil(() => rig.Transport.Rgb == 0), "master/speaker OFF clears output");
            rig.Output.Configure(true, 100);
            Check(rig.RunUntil(() => rig.Transport.Rgb == 0x204080), "re-enable uses saved brightness");
            rig.Producer = null;
            Check(rig.RunUntil(() => rig.Transport.Rgb == 0), "stale game data clears speaker");
            rig.Transport.FailingHandle = rig.Handle;
            rig.Output.SubmitFrame(frame, rig.Now);
            Check(rig.RunUntil(() => rig.Output.State == GeneralCeilingOutput.StateFailed), "output failure is reported");
            var failedAt = rig.Transport.Attempts;
            rig.Run(1990);
            Check(rig.Transport.Attempts == failedAt, "a failed ceiling write waits 2 s before retrying");
            Check(!rig.Output.IsReady, "a failed ceiling is not ready");
            rig.Handle = 2;
            rig.Output.SubmitFrame(frame, rig.Now);
            Check(rig.RunUntil(() => rig.Transport.Rgb == 0x204080 && rig.Transport.LastHandle == 2),
                "new IO4 handle restores latest colour");
            rig.Handle = 0;
            Check(rig.RunUntil(() => rig.Output.State == GeneralCeilingOutput.StateWaiting), "no IO4 handle is reported as waiting");
            rig.Handle = 2;
            rig.Output.SubmitFrame(frame, rig.Now);
            rig.RunUntil(() => rig.Output.IsReady);
            rig.Output.Destroy(rig.Handle, rig.Transport);
            Check(rig.Transport.Rgb == 0, "destroy clears RGB");
            var writes = rig.Transport.Writes;
            rig.Output.SubmitFrame(frame, rig.Now);
            rig.Run(100);
            Check(rig.Transport.Writes == writes, "a destroyed ceiling writes nothing more");
        }

        /// <summary>A steady color renewed every 400 ms stays lit past the one-second staleness, and blanks without renewal.</summary>
        [Test]
        public void OniimaiLightingHeartbeat()
        {
            var frame = new int[9];
            Array.Fill(frame, 0x204080);
            var ceiling = new CeilingRig { Producer = frame, ProducerPeriod = 400 };
            Check(ceiling.RunUntil(() => ceiling.Transport.Rgb == 0x204080), "the steady color reaches the ceiling");
            Check(ceiling.Output.IsReady, "the ceiling channel accepts frames");
            var writes = ceiling.Transport.Writes;
            ceiling.Run(1500);
            Check(ceiling.Transport.Rgb == 0x204080 && ceiling.Transport.Writes == writes,
                "a steady color resubmitted every 400 ms never goes dark");
            ceiling.Producer = null;
            Check(ceiling.RunUntil(() => ceiling.Transport.Rgb == 0), "without submissions the ceiling blanks after the timeout");

            var ring = new LedRig { Producer = frame, ProducerPeriod = 400 };
            Check(!ring.Session.IsReady, "a stopped LED board accepts no frame");
            ring.Session.Configure(100, 0, false, false);
            ring.Start();
            Check(ring.RunUntil(() => ring.Rgb(0) == 0x204080), "the steady color reaches the ring");
            Check(ring.Session.IsReady, "the LED board accepts frames once open");
            ring.Run(1500);
            Check(ring.Rgb(0) == 0x204080, "a steady ring color resubmitted every 400 ms never goes dark");
            ring.Producer = null;
            Check(ring.RunUntil(() => ring.Rgb(0) == 0), "without submissions the ring blanks after the timeout");
            ring.Session.Destroy(ring.Now);
            Check(!ring.Session.IsReady, "a destroyed LED board accepts no frame");
        }

        /// <summary>Returns whether an action throws an exception of a type.</summary>
        /// <typeparam name="T">The exception type.</typeparam>
        /// <param name="action">The action.</param>
        /// <returns>True when it threw <typeparamref name="T"/>.</returns>
        private static bool Throws<T>(Action action) where T : Exception
        {
            try
            {
                action();
                return false;
            }
            catch (T)
            {
                return true;
            }
        }

        /// <summary>Returns an array filled with one value.</summary>
        /// <param name="length">The length.</param>
        /// <param name="value">The value.</param>
        /// <returns>The array.</returns>
        private static byte[] Fill(int length, byte value)
        {
            var bytes = new byte[length];
            Array.Fill(bytes, value);
            return bytes;
        }

        /// <summary>The assembly registrations are discovered once, ordered by priority and identifier, and validated.</summary>
        [Test]
        public void AndroidUsbRegistryDiscovery()
        {
            var registry = AndroidUsbProfileRegistry.Shared;
            Check(ReferenceEquals(registry, AndroidUsbProfileRegistry.Shared), "the shared registry is created once");
            Check(registry.Profiles.Count == 2 && registry.Profiles[0].Id == GeneralAndroidUsbProfile.ProfileId
                && registry.Profiles[1].Id == DaoAndroidUsbProfile.ProfileId, "vendor registrations are discovered in priority order");
            Check(registry.FindProfile(GeneralAndroidUsbProfile.ProfileId) is not null && registry.FindProfile("maipico") is null,
                "maipico is not implemented");
            var ordered = new AndroidUsbProfileRegistry(new[]
            {
                new AndroidUsbProfileRegistration(5, new StubProfile("b")),
                new AndroidUsbProfileRegistration(1, new StubProfile("z")),
                new AndroidUsbProfileRegistration(5, new StubProfile("a")),
            });
            Check(ordered.Profiles[0].Id == "z" && ordered.Profiles[1].Id == "a" && ordered.Profiles[2].Id == "b",
                "profiles order by priority, then by ordinal identifier");
            Check(Throws<InvalidOperationException>(() => new AndroidUsbProfileRegistry(new[]
            {
                new AndroidUsbProfileRegistration(1, new StubProfile("same")),
                new AndroidUsbProfileRegistration(2, new StubProfile("same")),
            })), "a repeated profile identifier is rejected");
            Check(Throws<InvalidOperationException>(() => new AndroidUsbProfileRegistry(new[]
            {
                new AndroidUsbProfileRegistration(1, new StubProfile(string.Empty)),
            })), "an empty profile identifier is rejected");
            Check(AndroidUsbProfileRegistry.FromAssembly(typeof(AndroidUsbProfileRegistry).Assembly).Profiles.Count == 2,
                "a fresh registry discovers the same registrations");
            var attribute = new AndroidUsbProfileAttribute(typeof(GeneralAndroidUsbProfileFactory), 7);
            Check(attribute.FactoryType == typeof(GeneralAndroidUsbProfileFactory) && attribute.Priority == 7,
                "the registration attribute keeps its factory and priority");
            Check(new GeneralAndroidUsbProfileFactory().Create().Id == GeneralAndroidUsbProfile.ProfileId
                && new DaoAndroidUsbProfileFactory().Create().Id == DaoAndroidUsbProfile.ProfileId,
                "the factories construct their profiles directly");
        }

        /// <summary>The recorded onii-mai composite device matches with IF0 IO4, the named CDC roles, and IF1 unclaimed.</summary>
        [Test]
        public void AndroidUsbOniimaiRecognition()
        {
            var registry = AndroidUsbProfileRegistry.Shared;
            var match = registry.Match(UsbFixtures.Oniimai("/dev/bus/usb/001/004", true, true));
            var binding = match.Binding as GeneralAndroidUsbBinding;
            Check(match.Kind == AndroidUsbMatchKind.Match && binding is not null && binding.ProfileId == GeneralAndroidUsbProfile.ProfileId,
                "onii-mai matches");
            Check(binding!.Io4!.Id == 0, "IF0 is the IO4 button board");
            Check(binding.Keyboard is null, "IF1 keyboard stays unclaimed in IO4 mode");
            Check(binding.Touch.Id == 3 && binding.TouchData.Id == 4, "named touch CDC control interface");
            Check(binding.Led!.Id == 5 && binding.LedData!.Id == 6, "named LED CDC control interface");

            var keyboardMode = UsbFixtures.OniimaiInterfaces(true);
            keyboardMode.RemoveAt(0);
            match = registry.Match(UsbFixtures.Device("/dev/k", 3235, 34, "SEGA", "onii-mai controller", true, keyboardMode));
            binding = match.Binding as GeneralAndroidUsbBinding;
            Check(match.Kind == AndroidUsbMatchKind.Match && binding!.Keyboard is not null && binding.Io4 is null,
                "keyboard button mode without IO4");

            var noUnion = UsbFixtures.OniimaiInterfaces(true);
            noUnion[3] = UsbFixtures.Cdc(3, "onii-mai Touch", -1);
            Check(registry.Match(UsbFixtures.Device("/dev/u", 3235, 33, "SEGA", "onii-mai controller", true, noUnion)).Kind
                == AndroidUsbMatchKind.Match, "without a union descriptor the next interface is the data interface");
        }

        /// <summary>Missing strings before the permission await it; complete descriptors decide afterwards.</summary>
        [Test]
        public void AndroidUsbOniimaiPermission()
        {
            var registry = AndroidUsbProfileRegistry.Shared;
            var unnamed = UsbFixtures.Oniimai("/dev/bus/usb/001/004", false, false);
            Check(registry.IsCandidate(unnamed), "3235:33 is prefiltered before permission");
            Check(registry.Match(unnamed).Kind == AndroidUsbMatchKind.AwaitingPermission, "missing strings await the permission");
            Check(registry.Select(new[] { unnamed }, 0, 0).Status == AndroidUsbSelectionStatus.PermissionRequired,
                "awaiting permission is reported");
            Check(registry.Match(UsbFixtures.Oniimai("/dev/bus/usb/001/004", false, true)).Kind == AndroidUsbMatchKind.Match,
                "cached interface names identify the controller before device strings");
            var partial = UsbFixtures.OniimaiInterfaces(false);
            partial[0] = UsbFixtures.OniimaiInterfaces(true)[0];
            var partiallyNamed = UsbFixtures.Device("/dev/p", 3235, 33, null, null, false, partial);
            Check(registry.Match(partiallyNamed).Kind == AndroidUsbMatchKind.AwaitingPermission,
                "only the IO4 name before the permission awaits the permission");
            var noTouchName = UsbFixtures.OniimaiInterfaces(true);
            noTouchName[3] = UsbFixtures.Cdc(3, null, 4);
            Check(registry.Match(UsbFixtures.Device("/dev/p", 3235, 33, null, null, false, noTouchName)).Kind
                == AndroidUsbMatchKind.AwaitingPermission, "a missing touch name before the permission awaits the permission");
            Check(registry.Select(new[] { partiallyNamed }, 0, 0).Action == AndroidUsbSelectionAction.RequestPermission,
                "a partially named candidate asks for the permission");
            Check(registry.Match(UsbFixtures.Oniimai("/dev/p", true, true)).Kind == AndroidUsbMatchKind.Match,
                "after the permission the complete composite descriptors match");
            Check(registry.Match(UsbFixtures.Device("/dev/p", 3235, 33, "SEGA", "onii-mai controller", true, noTouchName)).Kind
                == AndroidUsbMatchKind.Unsupported, "after the permission a missing touch interface is rejected");
        }

        /// <summary>Unrelated IO4 boards, wrong layouts, broken CDC pairs and duplicates.</summary>
        [Test]
        public void AndroidUsbOniimaiRejections()
        {
            var registry = AndroidUsbProfileRegistry.Shared;
            var noKeyboard = UsbFixtures.OniimaiInterfaces(true);
            noKeyboard[1] = UsbFixtures.Hid(1, "Other HID", null, UsbFixtures.In(3));
            Check(registry.Match(UsbFixtures.Device("/dev/p", 3235, 33, "SEGA", "onii-mai controller", true, noKeyboard)).Kind
                == AndroidUsbMatchKind.Unsupported, "after the permission IF1 must be the controller keyboard");
            var noIo4 = UsbFixtures.OniimaiInterfaces(true);
            noIo4[0] = UsbFixtures.Hid(0, "onii-mai NFC 2", null, UsbFixtures.In(3));
            Check(registry.Match(UsbFixtures.Device("/dev/p", 3235, 33, "SEGA", "onii-mai controller", true, noIo4)).Kind
                == AndroidUsbMatchKind.Unsupported, "after the permission IF0 must be the SEGA IO4 board");
            Check(registry.Match(UsbFixtures.Device("/dev/p", 3235, 33, "SEGA", "onii-mai controller", false, noIo4)).Kind
                == AndroidUsbMatchKind.AwaitingPermission, "an unverifiable layout before the permission still awaits it");

            var io4Only = UsbFixtures.Device("/dev/io4", 0x0CA3, 0x0021, "SEGA", "I/O CONTROL BD", true,
                new List<AndroidUsbInterfaceDescriptor> { UsbFixtures.Hid(0, "I/O CONTROL BD;15257;01;90;1831;6679A;00;", null, UsbFixtures.In(3)) });
            Check(registry.IsCandidate(io4Only), "the shared IO4 pair is inspected");
            Check(registry.Match(io4Only).Kind == AndroidUsbMatchKind.Unsupported, "an unrelated IO4 board is unsupported");
            var unsupported = registry.Select(new[] { io4Only }, 0, 0);
            Check(unsupported.Action == AndroidUsbSelectionAction.Unsupported
                && unsupported.Status == AndroidUsbSelectionStatus.UnsupportedDevice, "an inspected but unsupported device is reported");
            var otherIo4 = UsbFixtures.Device("/dev/io4c", 0x0CA3, 0x0022, "SEGA", "I/O CONTROL BD", true,
                new List<AndroidUsbInterfaceDescriptor>(io4Only.Interfaces));
            Check(!registry.IsCandidate(otherIo4) && registry.Match(otherIo4).Kind == AndroidUsbMatchKind.Unsupported,
                "another IO4 product ID is never opened");
            var io4SamePair = UsbFixtures.Device("/dev/io4b", 3235, 33, "SEGA", "I/O CONTROL BD", true,
                new List<AndroidUsbInterfaceDescriptor> { UsbFixtures.Hid(0, "I/O CONTROL BD;15257;01;", null, UsbFixtures.In(3)) });
            Check(registry.Match(io4SamePair).Kind == AndroidUsbMatchKind.Unsupported,
                "the shared numeric pair alone does not identify an onii-mai controller");

            var keyboardDevice = UsbFixtures.Device("/dev/kbd", 0x046D, 0xC31C, "Logitech", "Keyboard", true,
                new List<AndroidUsbInterfaceDescriptor> { UsbFixtures.Hid(0, "Keyboard", null, UsbFixtures.In(3)) });
            Check(!registry.IsCandidate(keyboardDevice) && registry.Match(keyboardDevice).Kind == AndroidUsbMatchKind.Unsupported,
                "an unrelated device is unsupported");
            var waiting = registry.Select(new[] { keyboardDevice }, 0, 0);
            Check(waiting.Action == AndroidUsbSelectionAction.Wait && waiting.Status == AndroidUsbSelectionStatus.WaitingForController,
                "unrelated devices do not change the waiting status");

            var broken = UsbFixtures.OniimaiInterfaces(true);
            broken[4] = UsbFixtures.Hid(4, null, null, UsbFixtures.In(3));
            Check(registry.Match(UsbFixtures.Device("/dev/b", 3235, 33, "SEGA", "onii-mai controller", true, broken)).Kind
                == AndroidUsbMatchKind.Unsupported, "a touch CDC without a class-10 data interface is rejected");
            var noBulkOut = UsbFixtures.OniimaiInterfaces(true);
            noBulkOut[6] = new AndroidUsbInterfaceDescriptor(6, 0, 10, 0, 0, null, -1, null, new[] { UsbFixtures.In(2) });
            Check(registry.Match(UsbFixtures.Device("/dev/b", 3235, 33, "SEGA", "onii-mai controller", true, noBulkOut)).Kind
                == AndroidUsbMatchKind.Unsupported, "an LED CDC data interface needs bulk IN and OUT");
            var io4NoIn = UsbFixtures.OniimaiInterfaces(true);
            io4NoIn[0] = UsbFixtures.Hid(0, "I/O CONTROL BD;15257;01;", null, UsbFixtures.Out(3));
            Check(registry.Match(UsbFixtures.Device("/dev/b", 3235, 33, "SEGA", "onii-mai controller", true, io4NoIn)).Kind
                == AndroidUsbMatchKind.Unsupported, "an IO4 board needs an interrupt IN endpoint");

            var duplicate = UsbFixtures.OniimaiInterfaces(true);
            duplicate.Add(UsbFixtures.Cdc(9, "onii-mai Touch", 10));
            duplicate.Add(UsbFixtures.Data(10));
            var ambiguous = UsbFixtures.Device("/dev/d", 3235, 33, "SEGA", "onii-mai controller", true, duplicate);
            Check(registry.Match(ambiguous).Kind == AndroidUsbMatchKind.Ambiguous, "duplicate touch interfaces are ambiguous");
            var ambiguity = registry.Select(new[] { ambiguous }, 0, 0);
            Check(ambiguity.Action == AndroidUsbSelectionAction.Ambiguous && ambiguity.Status == AndroidUsbSelectionStatus.AmbiguousDevice,
                "ambiguity is reported");
        }

        /// <summary>Role detection keeps the former name rules.</summary>
        [Test]
        public void AndroidUsbOniimaiRoles()
        {
            Check(GeneralAndroidUsbProfile.RoleOf(UsbFixtures.Hid(0, "  ONII-MAI io4 HID ", null)) == GeneralAndroidUsbProfile.Role.Io4,
                "named IO4 HID");
            Check(GeneralAndroidUsbProfile.RoleOf(UsbFixtures.Hid(0, "oniimai io4", null)) == GeneralAndroidUsbProfile.Role.Io4,
                "alternate spelling");
            Check(GeneralAndroidUsbProfile.RoleOf(UsbFixtures.Cdc(1, "onii-mai command", 2)) == GeneralAndroidUsbProfile.Role.None,
                "command channel unused");
            Check(GeneralAndroidUsbProfile.RoleOf(UsbFixtures.Hid(2, "onii-mai NFC", null)) == GeneralAndroidUsbProfile.Role.None,
                "NFC interface unused");
            Check(GeneralAndroidUsbProfile.RoleOf(UsbFixtures.Hid(0, "other io4", null)) == GeneralAndroidUsbProfile.Role.Io4,
                "IO4 names of other General controllers");
            Check(GeneralAndroidUsbProfile.RoleOf(UsbFixtures.Cdc(1, "CDC-ACM IF1", 2)) == GeneralAndroidUsbProfile.Role.None,
                "generic CDC names");
            var alternate = new AndroidUsbInterfaceDescriptor(3, 1, 2, 2, 0, "onii-mai Touch", 4, null,
                Array.Empty<AndroidUsbEndpointDescriptor>());
            Check(GeneralAndroidUsbProfile.RoleOf(alternate) == GeneralAndroidUsbProfile.Role.None, "alternate settings are ignored");
            Check(!GeneralAndroidUsbProfile.IsNamed("onii-mai") && GeneralAndroidUsbProfile.IsNamed(" Onii-Mai Touch ")
                && !GeneralAndroidUsbProfile.IsNamed(null), "onii-mai names need the prefix and a word after it");
        }

        /// <summary>Maimoller matches one compatible HID interface; output report selection and sizing follow HidSharp.</summary>
        [Test]
        public void AndroidUsbMaimollerRecognition()
        {
            var registry = AndroidUsbProfileRegistry.Shared;
            var numbered = UsbFixtures.DaoLayout(true);
            Check(numbered.IsNumbered && numbered.InputReports[0].PayloadSize == 7 && numbered.OutputReports[0].PayloadSize == 25,
                "numbered Dao report layout");
            Check(numbered.MaxOutputReportLength == 26 && numbered.MaxInputReportLength == 8,
                "HidSharp-style lengths include the report-ID slot");
            var unnumbered = UsbFixtures.DaoLayout(false);
            Check(!unnumbered.IsNumbered && unnumbered.InputReports[0].ReportId == 0, "unnumbered Dao report layout");
            var dao = UsbFixtures.Hid(0, null, numbered, UsbFixtures.In(3), UsbFixtures.Out(3));
            var match = registry.Match(UsbFixtures.Maimoller("/dev/m", true, dao));
            var binding = match.Binding as DaoAndroidUsbBinding;
            Check(match.Kind == AndroidUsbMatchKind.Match && binding is not null && ReferenceEquals(binding.Hid, dao),
                "Maimoller matches its HID interface");
            Check(binding!.HasOutput && binding.OutputReportId == 1 && binding.OutputReportLength == 26,
                "Maimoller LED frames use the descriptor's output report ID");
            var tiny = new AndroidUsbHidReportLayout(false, new[] { new AndroidUsbHidReport(0, 4) }, Array.Empty<AndroidUsbHidReport>());
            Check(!DaoAndroidUsbProfile.TryFindOutputReport(UsbFixtures.Hid(0, null, tiny, UsbFixtures.In(3)), out _),
                "a descriptor without a large output report accepts no LED frame");
            var several = new AndroidUsbHidReportLayout(true, new[] { new AndroidUsbHidReport(1, 7) },
                new[] { new AndroidUsbHidReport(9, 30), new AndroidUsbHidReport(1, 63), new AndroidUsbHidReport(4, 25) });
            Check(DaoAndroidUsbProfile.TryFindOutputReport(UsbFixtures.Hid(0, null, several, UsbFixtures.In(3)), out var report)
                && report.ReportId == 1 && report.PayloadSize == 63, "output report ID 1 is selected with its descriptor size");
            var shortOutput = new AndroidUsbHidReportLayout(true, new[] { new AndroidUsbHidReport(1, 7) },
                new[] { new AndroidUsbHidReport(1, 24), new AndroidUsbHidReport(4, 25) });
            Check(!DaoAndroidUsbProfile.TryFindOutputReport(UsbFixtures.Hid(0, null, shortOutput, UsbFixtures.In(3)), out _),
                "only output report ID 1 with 25 payload bytes carries the LED frame");
            Check(!DaoAndroidUsbProfile.TryFindOutputReport(UsbFixtures.Hid(0, null, unnumbered, UsbFixtures.In(3)), out _),
                "an unnumbered output report never carries the LED frame");
            var unity = new byte[26];
            unity[1] = 7;
            unity[25] = 9;
            var sized = new byte[26];
            DaoAndroidUsbProfile.SizeOutput(unity, 1, sized);
            Check(sized[0] == 1 && sized[1] == 7 && sized[25] == 9, "Unity LED frames take the numbered ID");
            sized = new byte[31];
            DaoAndroidUsbProfile.SizeOutput(unity, 0, sized);
            Check(sized[0] == 0 && sized[25] == 9 && sized[30] == 0, "longer output reports are zero padded");
            sized = new byte[26];
            DaoAndroidUsbProfile.SizeOutput(unity, 0, sized);
            Check(sized[25] == 9, "exact output reports keep the cabinet brightness");
            sized = new byte[11];
            DaoAndroidUsbProfile.SizeOutput(unity, 2, sized);
            Check(sized[0] == 2 && sized[1] == 7 && sized[10] == 0, "shorter output reports are truncated");
            Check(registry.Match(UsbFixtures.Maimoller("/dev/m", false, UsbFixtures.Hid(0, null, null, UsbFixtures.In(3)))).Kind
                == AndroidUsbMatchKind.AwaitingPermission, "report descriptors need the permission");
            Check(registry.Match(UsbFixtures.Maimoller("/dev/m", true, UsbFixtures.Hid(0, null, tiny, UsbFixtures.In(3)))).Kind
                == AndroidUsbMatchKind.Unsupported, "an incompatible report layout is rejected");
            Check(registry.Match(UsbFixtures.Maimoller("/dev/m", true, UsbFixtures.Hid(0, null, numbered))).Kind
                == AndroidUsbMatchKind.Unsupported, "a HID interface without an interrupt IN endpoint is rejected");
            var second = UsbFixtures.Hid(1, null, unnumbered, UsbFixtures.In(3));
            var both = registry.Match(UsbFixtures.Maimoller("/dev/m", true, second, dao));
            Check(both.Kind == AndroidUsbMatchKind.Match && ReferenceEquals((both.Binding as DaoAndroidUsbBinding)?.Hid, dao),
                "another HID interface never competes with the gameplay interface 0");
            Check(registry.Match(UsbFixtures.Maimoller("/dev/m", true, dao, dao)).Kind == AndroidUsbMatchKind.Ambiguous,
                "a repeated gameplay interface is ambiguous");
            Check(registry.Match(UsbFixtures.Maimoller("/dev/m", true, UsbFixtures.Hid(1, null, numbered, UsbFixtures.In(3)))).Kind
                == AndroidUsbMatchKind.Unsupported, "a Dao layout on another interface is not the gameplay interface");
            Check(registry.Match(UsbFixtures.Maimoller("/dev/m", true, UsbFixtures.Hid(0, null, unnumbered, UsbFixtures.In(3)))).Kind
                == AndroidUsbMatchKind.Unsupported, "an unnumbered interface 0 is rejected");
            var otherId = new AndroidUsbHidReportLayout(true, new[] { new AndroidUsbHidReport(2, 7) }, Array.Empty<AndroidUsbHidReport>());
            Check(registry.Match(UsbFixtures.Maimoller("/dev/m", true, UsbFixtures.Hid(0, null, otherId, UsbFixtures.In(3)))).Kind
                == AndroidUsbMatchKind.Unsupported, "an interface 0 without input report ID 1 is rejected");
            var shortInput = new AndroidUsbHidReportLayout(true, new[] { new AndroidUsbHidReport(1, 6) }, Array.Empty<AndroidUsbHidReport>());
            Check(registry.Match(UsbFixtures.Maimoller("/dev/m", true, UsbFixtures.Hid(0, null, shortInput, UsbFixtures.In(3)))).Kind
                == AndroidUsbMatchKind.Unsupported, "input report ID 1 needs seven payload bytes");
            var alternate = new AndroidUsbInterfaceDescriptor(0, 1, 3, 0, 0, null, -1, numbered, new[] { UsbFixtures.In(3) });
            Check(registry.Match(UsbFixtures.Maimoller("/dev/m", true, alternate)).Kind == AndroidUsbMatchKind.Unsupported,
                "an alternate setting of interface 0 is not bound");
            Check(registry.Match(UsbFixtures.Device("/dev/x", 0x0E8F, 0x1225, null, null, true,
                new List<AndroidUsbInterfaceDescriptor> { dao })).Kind == AndroidUsbMatchKind.Unsupported, "wrong product ID");
            Check(registry.Match(UsbFixtures.Device("/dev/x", 0x0E8E, 0x1224, null, null, true,
                new List<AndroidUsbInterfaceDescriptor> { dao })).Kind == AndroidUsbMatchKind.Unsupported, "wrong vendor ID");
        }

        /// <summary>Deterministic selection: current preference, ordinal path order, denied attachments and one request.</summary>
        [Test]
        public void AndroidUsbSelection()
        {
            var registry = AndroidUsbProfileRegistry.Shared;
            var dao = UsbFixtures.Hid(0, null, UsbFixtures.DaoLayout(true), UsbFixtures.In(3), UsbFixtures.Out(3));
            var first = UsbFixtures.Oniimai("/dev/bus/usb/001/004", true, true, 11);
            var other = UsbFixtures.Maimoller("/dev/bus/usb/001/002", true, 12, dao);
            var both = new[] { first, other };
            var selection = registry.Select(both, 0, 0);
            Check(selection.Action == AndroidUsbSelectionAction.Open && ReferenceEquals(selection.Device, other)
                && selection.Binding is DaoAndroidUsbBinding && selection.Status == AndroidUsbSelectionStatus.Connecting,
                "deterministic choice by device path");
            Check(ReferenceEquals(registry.Select(new[] { other, first }, 0, 0).Device, other), "enumeration order does not matter");
            Check(ReferenceEquals(registry.Select(both, first.Attachment, 0).Device, first), "the current controller is kept");
            Check(ReferenceEquals(registry.Select(both, 99, 0).Device, other), "a detached current controller is not preferred");
            var io4Only = UsbFixtures.Device("/dev/io4", 3235, 33, "SEGA", "I/O CONTROL BD", true,
                new List<AndroidUsbInterfaceDescriptor> { UsbFixtures.Hid(0, "I/O CONTROL BD;15257;01;", null, UsbFixtures.In(3)) });
            Check(registry.Select(new[] { io4Only }, 0, 0).Action != AndroidUsbSelectionAction.Open, "nothing matching selects nothing");

            var deniedA = UsbFixtures.Oniimai("/dev/a", false, true, 21);
            var grantedB = UsbFixtures.Maimoller("/dev/b", true, 22, dao);
            var ask = registry.Select(new[] { deniedA, grantedB }, 0, 0);
            Check(registry.Match(deniedA).Kind == AndroidUsbMatchKind.Match && ask.Action == AndroidUsbSelectionAction.RequestPermission
                && ReferenceEquals(ask.Device, deniedA), "the identifiable unpermitted device sorts first and asks");
            var denied = UsbFixtures.Oniimai("/dev/a", false, true, 21, true);
            var chosen = registry.Select(new[] { denied, grantedB }, 0, 0);
            Check(chosen.Action == AndroidUsbSelectionAction.Open && ReferenceEquals(chosen.Device, grantedB),
                "the granted device is selected once the denied one is skipped");
            var onlyDenied = registry.Select(new[] { denied }, 0, 0);
            Check(onlyDenied.Action == AndroidUsbSelectionAction.Wait && onlyDenied.Status == AndroidUsbSelectionStatus.PermissionDenied,
                "a denied device is not asked again during its attachment");
            var pending = registry.Select(new[] { deniedA }, 0, 21);
            Check(pending.Action == AndroidUsbSelectionAction.Wait && pending.Status == AndroidUsbSelectionStatus.PermissionRequired,
                "only one permission request is outstanding");
            var unnamed = UsbFixtures.Oniimai("/dev/c", false, false, 31);
            var deniedUnnamed = UsbFixtures.Oniimai("/dev/0", false, false, 30, true);
            var next = registry.Select(new[] { deniedUnnamed, unnamed }, 0, 0);
            Check(next.Action == AndroidUsbSelectionAction.RequestPermission && ReferenceEquals(next.Device, unnamed),
                "another supported candidate is asked when the first was denied");
            Check(Throws<ArgumentNullException>(() => registry.Select(null!, 0, 0)), "selection needs the device list");
        }

        /// <summary>The candidate rules JSON installed before the USB host starts.</summary>
        [Test]
        public void AndroidUsbCandidateRulesJson()
        {
            var json = AndroidUsbProfileRegistry.Shared.CandidateRulesJson;
            Check(json == "{\"version\":1,\"rules\":["
                + "{\"profile\":\"general\",\"vendorId\":3235,\"productId\":33,\"names\":[]},"
                + "{\"profile\":\"general\",\"vendorId\":-1,\"productId\":-1,\"names\":[\"onii-mai \",\"oniimai \"]},"
                + "{\"profile\":\"dao\",\"vendorId\":3727,\"productId\":4644,\"names\":[],\"hidProbeInterfaces\":[0]}]}",
                "candidate rules JSON: only the exact Dao rule may claim its gameplay interface for a report probe");
            var parsed = AndroidUsbJson.Parse(json);
            Check(AndroidUsbJson.Array(parsed, "rules").Count == 3, "candidate rules JSON parses");
            var named = UsbFixtures.Device("/dev/n", 1, 2, null, "  ONIIMAI Pad", false, new List<AndroidUsbInterfaceDescriptor>());
            Check(AndroidUsbProfileRegistry.Shared.IsCandidate(named), "a named product is a candidate whatever its IDs");
            Check(Throws<ArgumentException>(() => new AndroidUsbCandidateRule(-1, -1, Array.Empty<string>())),
                "a rule without constraint is rejected");
            var probe = AndroidUsbCandidateRule.ForDeviceWithHidProbe(0x0E8F, 0x1224, 2, 0, 2);
            Check(probe.HidProbeInterfaces.Count == 2 && probe.HidProbeInterfaces[0] == 0 && probe.HidProbeInterfaces[1] == 2,
                "forced HID probe interfaces are sorted and deduplicated");
            Check(AndroidUsbCandidateRule.ForDevice(1, 2).HidProbeInterfaces.Count == 0
                && AndroidUsbCandidateRule.ForNames("pad").HidProbeInterfaces.Count == 0, "ordinary rules force no probe");
            Check(Throws<ArgumentException>(() => new AndroidUsbCandidateRule(-1, -1, new[] { "pad" }, new[] { 0 }))
                && Throws<ArgumentException>(() => new AndroidUsbCandidateRule(0x0E8F, -1, Array.Empty<string>(), new[] { 0 }))
                && Throws<ArgumentException>(() => new AndroidUsbCandidateRule(-1, 0x1224, Array.Empty<string>(), new[] { 0 })),
                "only an exact vendor and product ID may force a HID report probe");
            Check(Throws<ArgumentOutOfRangeException>(() => AndroidUsbCandidateRule.ForDeviceWithHidProbe(1, 2, -1))
                && Throws<ArgumentOutOfRangeException>(() => AndroidUsbCandidateRule.ForDeviceWithHidProbe(1, 2, 256))
                && AndroidUsbCandidateRule.ForDeviceWithHidProbe(1, 2, 255).HidProbeInterfaces[0] == 255,
                "forced HID probe interfaces are USB interface numbers");
            Check(Throws<ArgumentNullException>(() => new AndroidUsbCandidateRule(1, 2, Array.Empty<string>(), null!)),
                "forced HID probe interfaces are required");
            var dao = new DaoAndroidUsbProfile().CandidateRules;
            Check(dao.Count == 1 && dao[0].VendorId == DaoAndroidUsbProfile.VendorId && dao[0].ProductId == DaoAndroidUsbProfile.ProductId
                && dao[0].HidProbeInterfaces.Count == 1 && dao[0].HidProbeInterfaces[0] == DaoAndroidUsbProfile.GameplayInterfaceId,
                "the Dao rule forces the report probe of its gameplay interface only");
        }

        /// <summary>Descriptor snapshots parse from Java's JSON, keep nullable strings and reject malformed documents.</summary>
        [Test]
        public void AndroidUsbDescriptorJson()
        {
            var json = "{\"revision\":42,\"devices\":[{\"attachment\":7,\"path\":\"/dev/bus/usb/001/004\",\"vendorId\":3235,"
                + "\"productId\":33,\"manufacturer\":null,\"product\":\"onii-mai controller\",\"permitted\":true,\"denied\":false,"
                + "\"interfaces\":["
                + "{\"id\":0,\"alternate\":0,\"class\":3,\"subclass\":0,\"protocol\":0,\"name\":\"I/O CONTROL BD;15257;01;\",\"cdcData\":-1,"
                + "\"hid\":{\"numbered\":true,\"input\":[{\"id\":1,\"size\":63}],\"output\":[{\"id\":16,\"size\":63}]},"
                + "\"endpoints\":[{\"address\":129,\"type\":3,\"maxPacket\":64},{\"address\":1,\"type\":3,\"maxPacket\":64}]},"
                + "{\"id\":1,\"alternate\":0,\"class\":3,\"subclass\":1,\"protocol\":1,\"name\":\"onii-mai Keyboard\",\"cdcData\":-1,\"hid\":null,"
                + "\"endpoints\":[{\"address\":130,\"type\":3,\"maxPacket\":8}]},"
                + "{\"id\":3,\"alternate\":0,\"class\":2,\"subclass\":2,\"protocol\":1,\"name\":\"onii-mai Touch\",\"cdcData\":4,\"hid\":null,"
                + "\"endpoints\":[{\"address\":131,\"type\":3,\"maxPacket\":8}]},"
                + "{\"id\":4,\"alternate\":0,\"class\":10,\"subclass\":0,\"protocol\":0,\"name\":null,\"cdcData\":-1,\"hid\":null,"
                + "\"endpoints\":[{\"address\":132,\"type\":2,\"maxPacket\":64},{\"address\":4,\"type\":2,\"maxPacket\":64}]}]}]}";
            Check(AndroidUsbDescriptorSnapshot.TryParse(json, out var snapshot) && snapshot is not null, "descriptor snapshot parses");
            var device = snapshot!.Devices[0];
            Check(snapshot.Revision == 42 && device.Attachment == 7 && device.DevicePath == "/dev/bus/usb/001/004"
                && device.VendorId == 3235 && device.ProductId == 33 && device.Manufacturer is null
                && device.Product == "onii-mai controller" && device.IsPermitted && !device.IsDenied, "device fields");
            var io4 = device.Interfaces[0];
            Check(io4.HidReports is not null && io4.HidReports.IsNumbered && io4.HidReports.MaxInputReportLength == 64
                && io4.HidReports.OutputReports[0].ReportId == 16, "HID layout fields");
            Check(io4.Endpoints[0].IsIn && !io4.Endpoints[1].IsIn && io4.Endpoints[0].Type == 3 && io4.Endpoints[0].MaxPacketSize == 64,
                "endpoint direction comes from the address");
            Check(device.Interfaces[2].CdcDataInterface == 4 && device.Interfaces[3].Name is null
                && device.Interfaces[1].InterfaceProtocol == 1, "interface fields");
            var match = AndroidUsbProfileRegistry.Shared.Match(device);
            Check(match.Kind == AndroidUsbMatchKind.Match, "a parsed snapshot matches its profile");
            Check(!AndroidUsbDescriptorSnapshot.TryParse(null, out _), "a superseded revision is null");
            Check(!AndroidUsbDescriptorSnapshot.TryParse("{\"revision\":1,\"devices\":[{\"attachment\":1}]}", out _),
                "a device without a path is rejected");
            Check(!AndroidUsbDescriptorSnapshot.TryParse("{\"revision\":1,", out _), "truncated JSON is rejected");
            Check(!AndroidUsbDescriptorSnapshot.TryParse("{\"revision\":1,\"revision\":2}", out _), "repeated properties are rejected");
            Check(AndroidUsbJson.Parse("\"a\\u00e9\\n\\\"\"") as string == "a\u00e9\n\"", "JSON string escapes");
            var builder = new StringBuilder();
            AndroidUsbJson.WriteString(builder, "x\"\\\n\u0001");
            Check(AndroidUsbJson.Parse(builder.ToString()) as string == "x\"\\\n\u0001", "JSON strings round-trip");
        }

        /// <summary>The onii-mai open plan, in IO4 mode and in keyboard mode.</summary>
        [Test]
        public void AndroidUsbOniimaiPlan()
        {
            var binding = (GeneralAndroidUsbBinding)AndroidUsbProfileRegistry.Shared.Match(
                UsbFixtures.Oniimai("/dev/a", true, true, 5)).Binding!;
            var plan = binding.CreateOpenPlan();
            Check(plan.ProfileId == "general" && plan.Attachment == 5 && plan.Channels.Count == 3 && plan.KeyboardInterface == -1
                && plan.KeyRoutes.Count == 0, "the IO4-mode plan has three channels and no key route");
            var touch = plan.FindChannel(GeneralAndroidUsbBinding.TouchSlot)!;
            Check(touch.Kind == AndroidUsbTransferKind.CdcAcm && touch.InterfaceId == 3 && touch.DataInterfaceId == 4
                && touch.InEndpoint == 0x81 && touch.OutEndpoint == 0x01 && touch.BaudRate == 9600 && touch.DataBits == 8
                && touch.StopBits == 1 && touch.Parity == 0 && touch.Dtr && touch.Rts && touch.IsRequiredInput
                && touch.OutputPolicy == AndroidUsbOutputPolicy.None, "touch CDC at 9600 8N1 with DTR and RTS");
            Check(Encoding.ASCII.GetString(touch.StartupBytes) == "{HALT}{RSET}{STAT}"
                && Encoding.ASCII.GetString(touch.ClosingBytes) == "{HALT}", "touch startup and closing bytes");
            var io4 = plan.FindChannel(GeneralAndroidUsbBinding.Io4Slot)!;
            Check(io4.Kind == AndroidUsbTransferKind.Hid && io4.InterfaceId == 0 && io4.InEndpoint == 0x81 && io4.OutEndpoint == 0x01
                && io4.HidNumbered && io4.HidInputReportLength == 64 && io4.HidOutputReportId == 0x10
                && io4.HidOutputReportLength == 64 && io4.IsRequiredInput && io4.OutputPolicy == AndroidUsbOutputPolicy.LatestFrame
                && io4.OutputRetryFirstMs == 2000 && io4.OutputRetryMaxMs == 2000, "IO4 HID IN 64 and ceiling OUT 64 with 2 s retry");
            Check(io4.CloseSteps.Count == 1 && io4.CloseSteps[0].Payload.Length == 64 && io4.CloseSteps[0].Payload[0] == 0x10
                && io4.CloseSteps[0].Payload[1] == 0x41 && io4.CloseSteps[0].Payload[4] == 0 && io4.CloseSteps[0].ExpectedReply is null
                && io4.PauseSteps.Count == 1, "the ceiling blackout report is prearmed");
            var led = plan.FindChannel(GeneralAndroidUsbBinding.LedSlot)!;
            Check(led.Kind == AndroidUsbTransferKind.CdcAcm && led.InterfaceId == 5 && led.DataInterfaceId == 6 && led.BaudRate == 115200
                && !led.IsRequiredInput && led.OutputPolicy == AndroidUsbOutputPolicy.Acknowledged, "LED CDC at 115200 is optional output");
            var expected = GeneralProtocol.CreateTerminalBlackout(17, 0, true);
            var steps = led.CloseSteps.Count == 10 && led.PauseSteps.Count == 10;
            for (var i = 0; steps && i < 10; i++)
            {
                steps = OniimaiFixtures.Same(led.CloseSteps[i].Payload, expected[i].Packet)
                    && OniimaiFixtures.Same(led.CloseSteps[i].ExpectedReply!, expected[i].ExpectedReply)
                    && OniimaiFixtures.Same(led.PauseSteps[i].Payload, expected[i].Packet)
                    && led.CloseSteps[i].DeadlineMs == 700;
            }
            Check(steps, "the ring and cabinet blackout is prearmed with its exact ACKs and 700 ms deadlines");
            var cabinetOff = OniimaiFixtures.Decode(led.CloseSteps[9].Payload);
            Check(cabinetOff[3] == 0x39 && cabinetOff[4] == 0 && cabinetOff[5] == 0 && cabinetOff[6] == 0,
                "the prearmed blackout switches the cabinet light off after the ring commit");

            var root = AndroidUsbJson.Parse(plan.ToJson());
            var channels = AndroidUsbJson.Array(root, "channels");
            Check(AndroidUsbJson.Integer(root, "version") == 1 && AndroidUsbJson.String(root, "profile") == "general"
                && AndroidUsbJson.Integer(root, "attachment") == 5 && channels.Count == 3
                && AndroidUsbJson.Property(root, "keyboard") is null, "the plan JSON header");
            Check(AndroidUsbJson.Integer(channels[0], "baud") == 9600 && AndroidUsbJson.Array(channels[0], "startup").Count == 18
                && AndroidUsbJson.Integer(channels[0], "kind") == 1 && AndroidUsbJson.Boolean(channels[0], "dtr", false),
                "the plan JSON touch channel");
            var close = AndroidUsbJson.Array(channels[2], "close");
            Check(close.Count == 10 && AndroidUsbJson.Array(close[9], "reply").Count == expected[9].ExpectedReply.Length
                && AndroidUsbJson.Integer(close[9], "deadlineMs") == 700, "the plan JSON LED blackout");
            Check(AndroidUsbJson.Property(AndroidUsbJson.Array(channels[1], "close")[0], "reply") is null,
                "the plan JSON ceiling blackout has no reply");

            var keyboardMode = UsbFixtures.OniimaiInterfaces(true);
            keyboardMode.RemoveAt(0);
            var keyboard = (GeneralAndroidUsbBinding)AndroidUsbProfileRegistry.Shared.Match(
                UsbFixtures.Device("/dev/k", 3235, 34, "SEGA", "onii-mai controller", true, keyboardMode)).Binding!;
            var keyPlan = keyboard.CreateOpenPlan();
            Check(keyPlan.FindChannel(GeneralAndroidUsbBinding.Io4Slot) is null && keyPlan.KeyboardInterface == 1
                && keyPlan.KeyRoutes.Count == 12 && keyPlan.KeyRoutes[0].KeyCode == 51 && keyPlan.KeyRoutes[0].ButtonSlot == 0
                && keyPlan.KeyRoutes[11].KeyCode == 155 && keyPlan.KeyRoutes[11].ButtonSlot == AndroidControllerFrame.P1ButtonIndex,
                "keyboard mode routes the first-player key map and keypad * to P1 without an IO4 channel");
            var keys = AndroidUsbJson.Property(AndroidUsbJson.Parse(keyPlan.ToJson()), "keyboard");
            Check(AndroidUsbJson.Integer(keys, "interface") == 1 && AndroidUsbJson.Array(keys, "keys").Count == 12,
                "the plan JSON keyboard route");
        }

        /// <summary>The Maimoller plan keeps the report-ID convention and prearms a descriptor-sized blackout.</summary>
        [Test]
        public void AndroidUsbMaimollerPlan()
        {
            var dao = UsbFixtures.Hid(0, null, UsbFixtures.DaoLayout(true), UsbFixtures.In(3), UsbFixtures.Out(3));
            var plan = AndroidUsbProfileRegistry.Shared.Match(UsbFixtures.Maimoller("/dev/m", true, 3, dao)).Binding!.CreateOpenPlan();
            var hid = plan.Channels[0];
            Check(plan.Channels.Count == 1 && hid.Slot == 0 && hid.Kind == AndroidUsbTransferKind.Hid && hid.HidNumbered
                && hid.HidInputReportLength == 8 && hid.HidOutputReportId == 1 && hid.HidOutputReportLength == 26
                && hid.OutputPolicy == AndroidUsbOutputPolicy.LatestFrame && hid.OutputRetryFirstMs == 250
                && hid.OutputRetryMaxMs == 4000 && hid.OutEndpoint == 0x01, "numbered Maimoller plan");
            Check(hid.CloseSteps.Count == 1 && hid.CloseSteps[0].Payload.Length == 26 && hid.CloseSteps[0].Payload[0] == 1
                && Array.IndexOf(hid.CloseSteps[0].Payload, (byte)1, 1) < 0, "the descriptor-sized blackout report is prearmed");
            var json = AndroidUsbJson.Array(AndroidUsbJson.Parse(plan.ToJson()), "channels")[0];
            Check(hid.RefreshIntervalMs == 400 && AndroidUsbJson.Int32(json, "refreshIntervalMs") == 400,
                "the lit LED frame is refreshed every 400 ms, also in the plan JSON");
            Check(new AndroidUsbChannelPlan(0, AndroidUsbTransferKind.Hid, 0).RefreshIntervalMs == 0, "channels refresh nothing by default");
            Check(hid.HidInputReportId == 1 && hid.HidInputMinPayload == DaoAndroidUsbProfile.MinInputPayload
                && AndroidUsbJson.Int32(json, "hidInputId") == 1
                && AndroidUsbJson.Int32(json, "hidInputMinPayload") == DaoAndroidUsbProfile.MinInputPayload,
                "the plan names gameplay input report 1 and its minimum payload, also in the plan JSON");
            Check(new AndroidUsbChannelPlan(0, AndroidUsbTransferKind.Hid, 0).HidInputReportId == -1,
                "channels require no input report ID by default");
            var noInterruptOut = UsbFixtures.Hid(0, null, UsbFixtures.DaoLayout(true), UsbFixtures.In(3));
            var plain = AndroidUsbProfileRegistry.Shared.Match(UsbFixtures.Maimoller("/dev/m", true, 4, noInterruptOut)).Binding!.CreateOpenPlan();
            Check(plain.Channels[0].HidNumbered && plain.Channels[0].HidOutputReportId == 1 && plain.Channels[0].OutEndpoint == -1,
                "without interrupt OUT, output report ID 1 falls back to SET_REPORT");
            var inputOnly = new AndroidUsbHidReportLayout(true, new[] { new AndroidUsbHidReport(1, 7) }, Array.Empty<AndroidUsbHidReport>());
            var noOutput = AndroidUsbProfileRegistry.Shared.Match(UsbFixtures.Maimoller("/dev/m", true, 5,
                UsbFixtures.Hid(0, null, inputOnly, UsbFixtures.In(3)))).Binding!.CreateOpenPlan();
            Check(noOutput.Channels[0].OutputPolicy == AndroidUsbOutputPolicy.None && noOutput.Channels[0].CloseSteps.Count == 0
                && noOutput.Channels[0].RefreshIntervalMs == 0, "an input-only Maimoller has no output, no blackout and no refresh");
        }

        /// <summary>The batch format golden vector, written and read.</summary>
        [Test]
        public void AndroidUsbBatchGolden()
        {
            var batch = new AndroidUsbBatchWriter()
                .Add(AndroidUsbRecordKind.StreamData, 0, 0x11, 1, 990, new byte[] { 0x28, 0, 0, 0, 0, 0, 0, 0, 0x29 })
                .Add(AndroidUsbRecordKind.HidReport, 1, 0x12, 2, 995, new byte[] { 1, 2 })
                .ToArray(AndroidUsbBatchFlags.Reset | AndroidUsbBatchFlags.InputOpen, 0x0102030405060708, 7, 3, 9, 6, 1000, 5);
            Check(OniimaiFixtures.Same(batch, OniimaiFixtures.FromHex(UsbFixtures.GoldenBatchHex)), "the batch matches the golden vector");
            Check(AndroidUsbBatchCodec.TryReadHeader(OniimaiFixtures.FromHex(UsbFixtures.GoldenBatchHex), out var header),
                "the golden header reads");
            Check(header.Flags == (AndroidUsbBatchFlags.Reset | AndroidUsbBatchFlags.InputOpen) && header.CatalogueRevision == 0x0102030405060708
                && header.Attachment == 7 && header.BindingGeneration == 3 && header.DashboardToken == 9 && header.TransportStatus == 6
                && header.CutoffMs == 1000 && header.RecordCount == 2 && header.BindingPlanId == 5, "golden header fields");
            var offset = AndroidUsbBatchCodec.FirstRecordOffset(batch);
            Check(AndroidUsbBatchCodec.TryReadRecord(batch, ref offset, out var first) && first.Kind == AndroidUsbRecordKind.StreamData
                && first.Slot == 0 && first.Handle == 0x11 && first.Sequence == 1 && first.CaptureMs == 990 && first.Payload.Length == 9
                && first.Payload[0] == 0x28, "golden first record");
            Check(AndroidUsbBatchCodec.TryReadRecord(batch, ref offset, out var second) && second.Kind == AndroidUsbRecordKind.HidReport
                && second.Slot == 1 && second.Handle == 0x12 && second.Payload.Length == 2 && second.Payload[1] == 2, "golden second record");
            Check(offset == batch.Length && !AndroidUsbBatchCodec.TryReadRecord(batch, ref offset, out _), "golden batch ends exactly");
            var truncated = batch.AsSpan(0, batch.Length - 1);
            offset = AndroidUsbBatchCodec.FirstRecordOffset(truncated);
            AndroidUsbBatchCodec.TryReadRecord(truncated, ref offset, out _);
            Check(!AndroidUsbBatchCodec.TryReadRecord(truncated, ref offset, out _), "a truncated record is rejected");
            var wrongVersion = (byte[])batch.Clone();
            wrongVersion[0] = 2;
            Check(!AndroidUsbBatchCodec.TryReadHeader(wrongVersion, out _), "an unknown batch version is rejected");
            Check(!AndroidUsbBatchCodec.TryReadHeader(new byte[51], out _), "a short header is rejected");
        }

        /// <summary>onii-mai input: await neutral at open, quick taps, interleaved sources, center clicks and keyboard mode.</summary>
        [Test]
        public void AndroidUsbOniimaiDriverInput()
        {
            var rig = new DriverRig(new GeneralAndroidUsbDriver(true, false));
            rig.OpenChannels((GeneralAndroidUsbBinding.TouchSlot, 1), (GeneralAndroidUsbBinding.Io4Slot, 2));
            rig.Touch(1, 1L << 0, 1);
            Check(!rig.Input.TouchStates[0] && rig.Input.TouchClicks[0] == 0, "a held first report at connection is suppressed");
            rig.Touch(1, 0, 2);
            Check(rig.Driver.GetDiagnostics(2).IsGated, "input stays gated until IO4 reported");
            rig.Touch(1, 1L << 0, 3);
            Check(!rig.Input.TouchStates[0], "still waiting for IO4's initial report");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 1, 2, 1, 4, OniimaiFixtures.Io4Report(0, false))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 2, 5, OniimaiFixtures.TouchFrame(0))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 3, 6, OniimaiFixtures.TouchFrame(1L << 0)));
            Check(rig.Input.TouchStates[0] && rig.Input.TouchClicks[0] == 1, "every required stream neutral arms input");

            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.StreamData, 0, 1, 4, 7, OniimaiFixtures.TouchFrame(1L << 5))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 5, 8, OniimaiFixtures.TouchFrame(0)));
            Check(rig.Input.TouchClicks[5] == 1 && !rig.Input.TouchStates[5] && rig.Input.TouchHadOn[5] && rig.Input.TouchHadOff[5],
                "a quick tap inside one batch is one click without held state");

            rig.Touch(1, 1L << 3, 9);
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 1, 2, 2, 10, OniimaiFixtures.Io4Report(4, false))
                .Add(AndroidUsbRecordKind.HidReport, 1, 2, 3, 11, OniimaiFixtures.Io4Report(0, true)));
            Check(rig.Input.TouchStates[3] && rig.Input.ButtonClicks[2] == 1 && !rig.Input.ButtonStates[2]
                && rig.Input.ButtonStates[AndroidControllerFrame.P1ButtonIndex], "one source cannot release another; P1 is slot 9");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 1, 2, 4, 12, OniimaiFixtures.Io4Report(0, false))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 6, 12, OniimaiFixtures.TouchFrame(0)));

            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.StreamData, 0, 1, 7, 13, OniimaiFixtures.TouchFrame(1L << 16))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 8, 14, OniimaiFixtures.TouchFrame(3L << 16))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 9, 15, OniimaiFixtures.TouchFrame(1L << 17)));
            Check(rig.Input.TouchClicks[16] == 1 && rig.Input.TouchClicks[17] == 0, "C1 -> both -> C2 is one center click");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.StreamData, 0, 1, 10, 16, OniimaiFixtures.TouchFrame(0))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 11, 17, OniimaiFixtures.TouchFrame(1L << 16))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 12, 18, OniimaiFixtures.TouchFrame(0))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 13, 19, OniimaiFixtures.TouchFrame(1L << 17)));
            Check(rig.Input.TouchClicks[16] == 2, "C1 -> released -> C2 is two center clicks");
            Check(!rig.Input.TouchStates[AndroidControllerFrame.TransportSlotCount - 1], "the unused 35th touch slot stays released");
            rig.Apply(DriverRig.Open());
            Check(rig.Input.TouchStates[17] && rig.Input.TouchClicks[16] == 0, "an empty batch keeps the held state without clicks");

            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w.Add(AndroidUsbRecordKind.StreamData, 0, 1, 14, 20,
                OniimaiFixtures.TouchFrame(1L << 9)));
            Check(rig.Input.TouchStates[9] && !rig.Input.TouchStates[17], "RESET releases and accepts the next held report");
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset | AndroidUsbBatchFlags.AwaitNeutral),
                w => w.Add(AndroidUsbRecordKind.StreamData, 0, 1, 15, 21, OniimaiFixtures.TouchFrame(1L << 9))
                    .Add(AndroidUsbRecordKind.HidReport, 1, 2, 5, 21, OniimaiFixtures.Io4Report(0, false)));
            Check(!rig.Input.TouchStates[9], "RESET | AWAIT_NEUTRAL keeps a held control released");
            rig.Apply(AndroidUsbBatchFlags.None, w => w.Add(AndroidUsbRecordKind.StreamData, 0, 1, 16, 22,
                OniimaiFixtures.TouchFrame(1L << 9)));
            Check(!rig.Input.TouchStates[9] && rig.Driver.GetDiagnostics(22).IsGated, "closed gameplay ingress releases input");
            Check(!rig.Apply(DriverRig.Open(), 99), "a batch of another binding generation is not applied");

            var keyboard = new DriverRig(new GeneralAndroidUsbDriver(false, true));
            keyboard.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Opened, 0, 1, 0, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 1, 1, OniimaiFixtures.TouchFrame(0))
                .Add(AndroidUsbRecordKind.KeyEvent, 255, 0, 0, 2, new byte[] { 0, 1 })
                .Add(AndroidUsbRecordKind.KeyEvent, 255, 0, 0, 3, new byte[] { 0, 0 })
                .Add(AndroidUsbRecordKind.KeyEvent, 255, 0, 0, 4, new byte[] { (byte)AndroidControllerFrame.P1ButtonIndex, 1 }));
            Check(keyboard.Input.ButtonClicks[0] == 1 && !keyboard.Input.ButtonStates[0]
                && keyboard.Input.ButtonStates[AndroidControllerFrame.P1ButtonIndex] && keyboard.Driver.IsButtonConnected,
                "owned keys press the ring and P1 in keyboard mode");
            keyboard.Apply(DriverRig.Open(), 1, 600);
            Check(keyboard.Input.ButtonStates[AndroidControllerFrame.P1ButtonIndex], "owned keys never expire");
        }

        /// <summary>onii-mai touch and IO4 expire independently after more than 500 ms and rearm on a neutral report.</summary>
        [Test]
        public void AndroidUsbOniimaiDriverExpiry()
        {
            var rig = DriverRig.ArmedOniimai();
            rig.Touch(1, 1, 10);
            rig.Apply(DriverRig.Open(), 1, 510);
            Check(rig.Input.TouchStates[0], "a touch 500 ms old is still held");
            rig.Apply(DriverRig.Open(), 1, 511);
            Check(!rig.Input.TouchStates[0] && rig.Input.TouchHadOff[0], "stale sensor release after more than 500 ms");
            Check(!rig.Driver.IsTouchConnected, "a stale touch stream is not connected");
            rig.Touch(1, 1, 512);
            Check(!rig.Input.TouchStates[0], "stale held reports cannot re-press a menu");
            rig.Touch(1, 0, 513);
            rig.Touch(1, 1, 514);
            Check(rig.Input.TouchStates[0] && rig.Input.TouchClicks[0] == 1, "after a neutral report it presses again");

            rig = DriverRig.ArmedOniimai();
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 1, 2, 9, 1, OniimaiFixtures.Io4Report(1, false))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 9, 500, OniimaiFixtures.TouchFrame(1))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 10, 501, OniimaiFixtures.TouchFrame(0)), 1, 503);
            Check(rig.Input.TouchClicks[0] == 1 && !rig.Input.ButtonStates[0], "the stale HID cannot erase the touch press");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 1, 2, 10, 505, OniimaiFixtures.Io4Report(1, false)), 1, 505);
            Check(!rig.Input.ButtonStates[0], "a stuck HID resuming held cannot press a menu");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 1, 2, 11, 506, OniimaiFixtures.Io4Report(0, false))
                .Add(AndroidUsbRecordKind.HidReport, 1, 2, 12, 507, OniimaiFixtures.Io4Report(1, false)), 1, 507);
            Check(rig.Input.ButtonClicks[0] == 1 && rig.Input.ButtonStates[0], "after a neutral IO4 report it presses again");

            rig = DriverRig.ArmedOniimai();
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 1, 2, 9, 1, OniimaiFixtures.Io4Report(2, false))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 9, 2, OniimaiFixtures.TouchFrame(4))
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 10, 400, OniimaiFixtures.TouchFrame(4)), 1, 503);
            Check(rig.Input.TouchStates[2] && !rig.Input.ButtonStates[1], "a held touch keeps holding while only IO4 goes stale");
            var diagnostics = rig.Driver.GetDiagnostics(1000);
            Check(diagnostics.Touch == 0 && diagnostics.IsGated && !diagnostics.IsTouchLive, "a stale held stream is reported as gated");
            Check(rig.Input.TouchStates[2] && rig.Driver.GetDiagnostics(1000).Touch == 0, "diagnostics never expire or consume input");
            rig.Touch(1, 4, 1000);
            Check(rig.Input.TouchStates[2], "only the batch end expires a source; a fresh report still holds");
        }

        /// <summary>onii-mai channel records: gaps, partial frames, stale handles, closes and malformed IO4 reports.</summary>
        [Test]
        public void AndroidUsbOniimaiDriverChannels()
        {
            var rig = DriverRig.ArmedOniimai();
            rig.Touch(1, 1L << 4, 10);
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Gap, 0, 1, 20, 11, new byte[] { 1, 0, 0, 0 }), 1, 11);
            Check(!rig.Input.TouchStates[4], "a gap without a following frame releases the touch source");
            rig.Touch(1, 1L << 4, 12);
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Gap, 0, 1, 21, 13, new byte[] { 1, 0, 0, 0 })
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 22, 13, OniimaiFixtures.TouchFrame(1L << 4)), 1, 13);
            Check(rig.Input.TouchStates[4] && rig.Input.TouchClicks[4] == 0, "the first frame after a gap seeds the held state without a click");
            var frame = OniimaiFixtures.TouchFrame(1L << 6);
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.StreamData, 0, 1, 23, 14, frame.AsSpan(0, 4).ToArray())
                .Add(AndroidUsbRecordKind.Gap, 0, 1, 24, 14, new byte[] { 2, 0, 0, 0 })
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 25, 14, frame.AsSpan(4).ToArray()), 1, 14);
            Check(!rig.Input.TouchStates[6] && !rig.Input.TouchStates[4], "a partial frame across a gap never commits");

            rig = DriverRig.ArmedOniimai();
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Opened, 0, 5, 0, 1, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 1, 2, OniimaiFixtures.TouchFrame(1L << 7))
                .Add(AndroidUsbRecordKind.StreamData, 0, 5, 1, 2, OniimaiFixtures.TouchFrame(0)), 1, 2);
            Check(!rig.Input.TouchStates[7], "records of a retired touch handle are ignored");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.StreamData, 0, 5, 2, 3, OniimaiFixtures.TouchFrame(1L << 7))
                .Add(AndroidUsbRecordKind.Closed, 0, 1, 0, 3, Array.Empty<byte>()), 1, 3);
            Check(rig.Input.TouchStates[7], "closing a retired handle does not release the current one");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Failed, 0, 5, 0, 4, Array.Empty<byte>()), 1, 4);
            Check(!rig.Input.TouchStates[7] && !rig.Driver.IsTouchConnected, "a failed touch handle releases its source");

            rig = DriverRig.ArmedOniimai();
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 1, 2, 9, 1, OniimaiFixtures.Io4Report(1, false)), 1, 1);
            Check(rig.Input.ButtonStates[0] && !rig.Driver.TryTakeChannelFailure(out _, out _), "a valid IO4 report is no failure");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 1, 2, 10, 2, new byte[16]), 1, 2);
            Check(!rig.Input.ButtonStates[0] && rig.Driver.TryTakeChannelFailure(out var slot, out var handle) && slot == 1 && handle == 2,
                "a malformed IO4 report releases the buttons and recovers the channel");
            Check(!rig.Driver.TryTakeChannelFailure(out _, out _), "a channel failure is reported once");
        }

        /// <summary>The onii-mai ceiling follows the desired lighting through the latest-frame sink.</summary>
        [Test]
        public void AndroidUsbOniimaiDriverOutput()
        {
            var rig = DriverRig.ArmedOniimai();
            var driver = (GeneralAndroidUsbDriver)rig.Driver;
            var sink = new RecordingSink();
            var colors = new Color[8];
            for (var i = 0; i < 8; i++)
            {
                colors[i] = i < 4 ? new Color(1, 0, 0) : new Color(0, 0, 1);
            }
            driver.SetLighting(colors, 255, 100);
            driver.FlushOutput(100, sink);
            Check(sink.Payloads.Count == 1 && sink.Slots[0] == 1 && sink.Handles[0] == 2 && sink.Payloads[0].Length == 64
                && sink.Payloads[0][0] == 0x10 && sink.Payloads[0][4] == 0x80 && sink.Payloads[0][6] == 0 && sink.Payloads[0][8] == 0x80,
                "the ceiling report mixes the ring lamps for the IO4 handle");
            driver.SetLighting(colors, 255, 120);
            driver.FlushOutput(140, sink);
            Check(sink.Payloads.Count == 1, "a steady ceiling color is not resubmitted");
            var frame = new int[9];
            driver.CopyLighting(frame);
            Check(frame[0] == 0xFF0000 && frame[7] == 0x0000FF && frame[8] == 0xFFFFFF && driver.LightingRenewedMs == 120,
                "the ring frame is exposed for the acknowledged LED worker");
            driver.FlushOutput(1200, sink);
            Check(sink.Payloads.Count == 2 && sink.Payloads[1][4] == 0 && sink.Payloads[1][8] == 0,
                "an unrenewed ceiling color goes dark after one second");
            var none = new DriverRig(new GeneralAndroidUsbDriver(false, true));
            none.Driver.SetLighting(colors, 0, 0);
            none.Driver.FlushOutput(0, sink);
            Check(sink.Payloads.Count == 2, "keyboard mode has no ceiling output");
        }

        /// <summary>Maimoller input: bare generation, empty-batch hold, await neutral, undecodable reports and gaps.</summary>
        [Test]
        public void AndroidUsbMaimollerDriverInput()
        {
            var rig = new DriverRig(new DaoAndroidUsbDriver(1, 26));
            var held = UsbFixtures.DaoReport(1, 0x01, 0x01);
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Opened, 0, 3, 0, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.HidReport, 0, 3, 1, 1, held));
            Check(rig.Input.TouchStates[0] && rig.Input.ButtonStates[0] && rig.Input.ButtonClicks[0] == 1,
                "a bare new binding accepts a held report");
            rig.Apply(DriverRig.Open());
            Check(rig.Input.TouchStates[0] && rig.Input.ButtonStates[0] && rig.Input.ButtonClicks[0] == 0,
                "a change-only stream holds through an empty batch");
            rig.Apply(DriverRig.Open(), 1, 100000);
            Check(rig.Input.TouchStates[0], "a change-only stream never expires");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 0, 3, 2, 2, new byte[4]));
            Check(rig.Input.TouchStates[0], "an undecodable report is skipped");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Gap, 0, 3, 3, 3, new byte[] { 1, 0, 0, 0 }));
            Check(!rig.Input.TouchStates[0] && !rig.Input.ButtonStates[0], "a gap without a decodable report releases the source");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Gap, 0, 3, 4, 4, new byte[] { 1, 0, 0, 0 })
                .Add(AndroidUsbRecordKind.HidReport, 0, 3, 5, 4, held));
            Check(rig.Input.TouchStates[0], "the newest report after a gap gives the held state");
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.InputOpen | AndroidUsbBatchFlags.Reset | AndroidUsbBatchFlags.AwaitNeutral),
                w => w.Add(AndroidUsbRecordKind.HidReport, 0, 3, 6, 5, held));
            Check(!rig.Input.TouchStates[0] && rig.Driver.GetDiagnostics(5).IsGated, "after a real reattach a held report is ignored");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 0, 3, 7, 6, UsbFixtures.DaoReport(1, 0, 0))
                .Add(AndroidUsbRecordKind.HidReport, 0, 3, 8, 7, held));
            Check(rig.Input.TouchStates[0] && rig.Input.TouchClicks[0] == 1, "a neutral report arms the input again");
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.InputOpen | AndroidUsbBatchFlags.Reset),
                w => w.Add(AndroidUsbRecordKind.HidReport, 0, 3, 9, 8, held));
            Check(rig.Input.TouchStates[0], "a bare reset accepts the next held report");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 0, 9, 10, 9, UsbFixtures.DaoReport(1, 0, 0)));
            Check(rig.Input.TouchStates[0], "reports of another handle are ignored");
            var diagnostics = rig.Driver.GetDiagnostics(9);
            Check(diagnostics.Touch == 1 && diagnostics.Buttons == 1 && diagnostics.IsTouchLive && diagnostics.IsButtonsLive
                && !diagnostics.IsGated, "the decoded state reaches the diagnostics");

            var sensors = new bool[34];
            var buttons = new bool[12];
            var random = new System.Random(7);
            var equivalent = true;
            for (var n = 0; n < 200; n++)
            {
                var report = new byte[8];
                random.NextBytes(report);
                report[0] = 1;
                rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 0, 3, 11 + n, 10 + n, report));
                DaoProtocol.TryDecodeInput(report, sensors, buttons);
                for (var i = 0; i < 34; i++)
                {
                    equivalent &= rig.Input.TouchStates[i] == sensors[i];
                }
                for (var i = 0; i < 12; i++)
                {
                    equivalent &= rig.Input.ButtonStates[i] == buttons[i];
                }
            }
            Check(equivalent, "the Android driver decodes exactly like the Windows Dao codec");
        }

        /// <summary>Maimoller output: encoded once per change, sized to the descriptor and re-sent to a reopened handle.</summary>
        [Test]
        public void AndroidUsbMaimollerDriverOutput()
        {
            var rig = new DriverRig(new DaoAndroidUsbDriver(1, 30));
            var driver = (DaoAndroidUsbDriver)rig.Driver;
            var sink = new RecordingSink();
            var colors = new Color[8];
            colors[2] = new Color(1, 0, 0);
            driver.SetLighting(colors, 200, 0);
            driver.FlushOutput(0, sink);
            Check(sink.Payloads.Count == 0 && driver.IsOutputPending, "no output before the HID handle opened");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Opened, 0, 3, 0, 0, Array.Empty<byte>()));
            driver.FlushOutput(1, sink);
            var encoded = new byte[30];
            DaoProtocol.EncodeOutput(encoded, 0, colors, 200, 1f);
            var expected = new byte[30];
            DaoAndroidUsbProfile.SizeOutput(encoded, 1, expected);
            Check(sink.Payloads.Count == 1 && sink.Slots[0] == 0 && sink.Handles[0] == 3 && OniimaiFixtures.Same(sink.Payloads[0], expected)
                && expected[0] == 1 && expected[7] == 255 && expected[25] == 200 && expected[26] == 200 && expected[27] == 200,
                "Maimoller lights use the Dao encoder at the descriptor size, with the body and side brightness");
            driver.SetLighting(colors, 200, 2);
            driver.FlushOutput(2, sink);
            Check(sink.Payloads.Count == 1, "unchanged lights are not resubmitted");
            sink.Accept = false;
            colors[2] = new Color(0, 1, 0);
            driver.SetLighting(colors, 200, 3);
            driver.FlushOutput(3, sink);
            Check(sink.Payloads.Count == 2 && driver.IsOutputPending, "a rejected report stays pending");
            sink.Accept = true;
            driver.FlushOutput(4, sink);
            Check(sink.Payloads.Count == 3 && !driver.IsOutputPending, "a pending report is submitted again");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Opened, 0, 8, 0, 5, Array.Empty<byte>()));
            driver.FlushOutput(5, sink);
            Check(sink.Payloads.Count == 4 && sink.Handles[3] == 8, "a reopened handle receives the current lights");
            var inputOnly = new DriverRig(new DaoAndroidUsbDriver(-1, 0));
            inputOnly.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Opened, 0, 3, 0, 0, Array.Empty<byte>()));
            inputOnly.Driver.SetLighting(colors, 1, 0);
            inputOnly.Driver.FlushOutput(0, sink);
            Check(sink.Payloads.Count == 4, "an input-only Maimoller submits no output");
        }

        /// <summary>
        /// The composite Maimoller: the gameplay interface 0 with numbered report ID 1 is bound next to the configuration
        /// utility's unnumbered 64-byte diagnostic interface 2, which alone is unsupported.
        /// </summary>
        [Test]
        public void AndroidUsbMaimollerCompositeInterfaces()
        {
            var registry = AndroidUsbProfileRegistry.Shared;
            var gameplay = UsbFixtures.Hid(0, null, new AndroidUsbHidReportLayout(true, new[] { new AndroidUsbHidReport(1, 7) },
                new[] { new AndroidUsbHidReport(1, 63) }), UsbFixtures.In(3), UsbFixtures.Out(3));
            var diagnostic = UsbFixtures.Hid(2, null, new AndroidUsbHidReportLayout(false, new[] { new AndroidUsbHidReport(0, 64) },
                    new[] { new AndroidUsbHidReport(0, 64) }), new AndroidUsbEndpointDescriptor(0x83, 3, 64),
                new AndroidUsbEndpointDescriptor(0x03, 3, 64));
            var match = registry.Match(UsbFixtures.Maimoller("/dev/m", true, 6, gameplay, diagnostic));
            var binding = match.Binding as DaoAndroidUsbBinding;
            Check(match.Kind == AndroidUsbMatchKind.Match && binding is not null && ReferenceEquals(binding.Hid, gameplay),
                "interface 0 and the diagnostic interface 2 match interface 0, not ambiguously");
            Check(binding!.HasOutput && binding.OutputReportId == 1 && binding.OutputReportLength == 64,
                "LED frames use output report ID 1 with its 64-byte descriptor length");
            var hid = binding.CreateOpenPlan().Channels[0];
            Check(hid.InterfaceId == 0 && hid.InEndpoint == 0x81 && hid.OutEndpoint == 0x01 && hid.HidNumbered
                && hid.HidOutputReportId == 1 && hid.HidOutputReportLength == 64 && hid.CloseSteps[0].Payload.Length == 64,
                "the plan claims interface 0 with its own endpoints and a 64-byte blackout");
            Check(registry.Match(UsbFixtures.Maimoller("/dev/m", true, 7, diagnostic, gameplay)).Binding is DaoAndroidUsbBinding reversed
                && ReferenceEquals(reversed.Hid, gameplay), "the interface order does not matter");
            Check(registry.Match(UsbFixtures.Maimoller("/dev/m", true, 8, diagnostic)).Kind == AndroidUsbMatchKind.Unsupported,
                "the diagnostic interface 2 alone is unsupported");
        }

        /// <summary>
        /// The layout the controller reported on Android 17 after the scoped report-descriptor claim (2026-12-03): numbered
        /// Input, Output and Feature report ID 1 with 63 payload bytes on IF0, endpoints 0x84 and 0x03; IF1 and IF2 are
        /// published without a layout, as the forced probe leaves them.
        /// </summary>
        [Test]
        public void AndroidUsbMaimollerCapturedLayout()
        {
            var gameplay = UsbFixtures.Hid(0, "SkyStar", new AndroidUsbHidReportLayout(true, new[] { new AndroidUsbHidReport(1, 63) },
                    new[] { new AndroidUsbHidReport(1, 63) }), new AndroidUsbEndpointDescriptor(0x84, 3, 64),
                new AndroidUsbEndpointDescriptor(0x03, 3, 64));
            var second = UsbFixtures.Hid(1, "Sky Star", null, new AndroidUsbEndpointDescriptor(0x81, 3, 64),
                new AndroidUsbEndpointDescriptor(0x02, 3, 64));
            var third = UsbFixtures.Hid(2, null, null, new AndroidUsbEndpointDescriptor(0x85, 3, 64),
                new AndroidUsbEndpointDescriptor(0x06, 3, 64));
            var device = UsbFixtures.Maimoller("/dev/bus/usb/001/003", true, 9, gameplay, second, third);
            var match = AndroidUsbProfileRegistry.Shared.Match(device);
            var binding = match.Binding as DaoAndroidUsbBinding;
            Check(match.Kind == AndroidUsbMatchKind.Match && binding is not null && ReferenceEquals(binding.Hid, gameplay),
                "the captured IF0 layout binds; the shallow IF1 and IF2 never compete");
            Check(binding!.HasOutput && binding.OutputReportId == 1 && binding.OutputReportLength == 64,
                "LED frames use the captured 64-byte output report ID 1");
            var hid = binding.CreateOpenPlan().Channels[0];
            Check(hid.InterfaceId == 0 && hid.InEndpoint == 0x84 && hid.OutEndpoint == 0x03 && hid.HidNumbered
                && hid.HidInputReportLength == 64 && hid.HidOutputReportId == 1 && hid.HidOutputReportLength == 64,
                "the plan reads 64-byte input from 0x84 and writes 64-byte output to 0x03");
        }

        /// <summary>Maimoller input: a report of another ID, such as a stray diagnostic report, never changes the held state.</summary>
        [Test]
        public void AndroidUsbMaimollerStrayReportId()
        {
            var rig = new DriverRig(new DaoAndroidUsbDriver(1, 64));
            var stray = new byte[] { 2, 0x01, 0, 0, 0, 0, 0x01, 0 };
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Opened, 0, 3, 0, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.HidReport, 0, 3, 1, 1, stray));
            Check(!rig.Input.TouchStates[0] && rig.Input.TouchClicks[0] == 0 && !rig.Input.ButtonStates[0]
                && rig.Input.ButtonClicks[0] == 0, "a stray report starting 02 01 sets neither A1 nor a click");
            var held = UsbFixtures.DaoReport(1, 0x01, 0x01);
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 0, 3, 2, 2, held));
            Check(rig.Input.TouchStates[0] && rig.Input.TouchClicks[0] == 1 && rig.Input.ButtonStates[0],
                "report ID 1 presses A1 and the first ring button");
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 0, 3, 3, 3, new byte[] { 2, 0, 0, 0, 0, 0, 0, 0 })
                .Add(AndroidUsbRecordKind.HidReport, 0, 3, 4, 4, new byte[8]));
            Check(rig.Input.TouchStates[0] && rig.Input.ButtonStates[0] && rig.Input.TouchClicks[0] == 0,
                "a neutral report of another ID or an unnumbered one releases nothing");
            var longReport = new byte[64];
            longReport[0] = 1;
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 0, 3, 5, 5, longReport));
            Check(!rig.Input.TouchStates[0] && !rig.Input.ButtonStates[0], "a 64-byte report ID 1 is decoded");
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.InputOpen | AndroidUsbBatchFlags.Reset | AndroidUsbBatchFlags.AwaitNeutral),
                w => w.Add(AndroidUsbRecordKind.HidReport, 0, 3, 6, 6, held));
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 0, 3, 7, 7, new byte[] { 2, 0, 0, 0, 0, 0, 0, 0 })
                .Add(AndroidUsbRecordKind.HidReport, 0, 3, 8, 8, held));
            Check(!rig.Input.TouchStates[0] && rig.Driver.GetDiagnostics(8).IsGated,
                "a neutral report of another ID never arms the input after a reattach");
        }

        /// <summary>
        /// The Maimoller keepalive contract: the plan asks Java to refresh the lit LED frame every 400 ms and prearms the
        /// blackout that a pause or close writes instead, while Unity submits nothing to a never-lit handle and an unchanged
        /// frame only once, so the refresh alone keeps the controller from its idle lights.
        /// </summary>
        [Test]
        public void AndroidUsbMaimollerRefreshContract()
        {
            var dao = UsbFixtures.Hid(0, null, new AndroidUsbHidReportLayout(true, new[] { new AndroidUsbHidReport(1, 7) },
                new[] { new AndroidUsbHidReport(1, 63) }), UsbFixtures.In(3), UsbFixtures.Out(3));
            var match = AndroidUsbProfileRegistry.Shared.Match(UsbFixtures.Maimoller("/dev/m", true, 9, dao));
            var binding = (DaoAndroidUsbBinding)match.Binding!;
            var hid = binding.CreateOpenPlan().Channels[0];
            Check(hid.OutputPolicy == AndroidUsbOutputPolicy.LatestFrame && hid.RefreshIntervalMs == 400,
                "the lit LED frame is refreshed every 400 ms, within the controller's 500 ms idle timeout");
            foreach (var steps in new[] { hid.PauseSteps, hid.CloseSteps })
            {
                var dark = steps[0].Payload;
                Check(steps.Count == 1 && dark.Length == 64 && dark[0] == 1 && Array.FindIndex(dark, 1, b => b != 0) < 0,
                    "pause and close write the 64-byte blackout");
            }

            var rig = new DriverRig(binding.CreateDriver());
            var sink = new RecordingSink();
            rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Opened, 0, 3, 0, 0, Array.Empty<byte>()));
            rig.Driver.FlushOutput(0, sink);
            Check(sink.Payloads.Count == 0, "a never-lit handle receives no frame, so Java has nothing to refresh");
            var colors = new Color[8];
            colors[0] = new Color(1, 1, 1);
            for (var frame = 1; frame <= 10; frame++)
            {
                rig.Driver.SetLighting(colors, 0x80, frame * 100);
                rig.Driver.FlushOutput(frame * 100, sink);
            }
            Check(sink.Payloads.Count == 1 && sink.Payloads[0].Length == 64 && sink.Payloads[0][27] == 0x80,
                "an unchanged lit frame is submitted once; Java refreshes it");
        }

        /// <summary>
        /// Maimoller output: a 64-byte report drives the circle, body and side brightness and the white billboard, and a
        /// 26-byte one only the circle brightness, without overflowing.
        /// </summary>
        [Test]
        public void AndroidUsbMaimollerDriverCabinetBrightness()
        {
            var sink = new RecordingSink();
            var full = new DriverRig(new DaoAndroidUsbDriver(1, 64));
            full.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Opened, 0, 3, 0, 0, Array.Empty<byte>()));
            full.Driver.SetLighting(new Color[8], 0x80, 0);
            full.Driver.FlushOutput(0, sink);
            var report = sink.Payloads[0];
            Check(report.Length == 64 && report[0] == 1 && report[25] == 0x80 && report[26] == 0x80 && report[27] == 0x80
                && report[28] == 0x80 && report[29] == 0x80 && report[30] == 0x80 && Array.IndexOf(report, (byte)0x80, 31) < 0,
                "a 64-byte report drives the circle, body and side brightness and the white billboard");
            var compact = new DriverRig(new DaoAndroidUsbDriver(1, 26));
            compact.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.Opened, 0, 3, 0, 0, Array.Empty<byte>()));
            compact.Driver.SetLighting(new Color[8], 0x80, 0);
            compact.Driver.FlushOutput(0, sink);
            Check(sink.Payloads.Count == 2 && sink.Payloads[1].Length == 26 && sink.Payloads[1][0] == 1 && sink.Payloads[1][25] == 0x80,
                "a 26-byte report drives only the circle brightness");
        }
    }

    /// <summary>Builds and inspects onii-mai wire fixtures independently of the production encoders.</summary>
    internal static class OniimaiFixtures
    {
        /// <summary>Builds one touch frame: <c>(</c>, seven bytes of five sensor bits each, <c>)</c>.</summary>
        /// <param name="sensors">The physical sensors, bits 0 to 33.</param>
        /// <returns>The frame.</returns>
        internal static byte[] TouchFrame(long sensors)
        {
            var frame = new byte[9];
            frame[0] = 40;
            frame[8] = 41;
            for (var i = 0; i < 34; i++)
            {
                if ((sensors & (1L << i)) != 0)
                {
                    frame[1 + (i / 5)] |= (byte)(1 << (i % 5));
                }
            }
            return frame;
        }

        /// <summary>Reads every committed touch frame of a chunk.</summary>
        /// <param name="parser">The parser.</param>
        /// <param name="chunk">The bytes.</param>
        /// <returns>The frames in order.</returns>
        internal static List<long> ReadTouch(GeneralTouchStreamParser parser, ReadOnlySpan<byte> chunk)
        {
            var frames = new List<long>();
            while (parser.TryRead(ref chunk, out var sensors))
            {
                frames.Add(sensors);
            }
            return frames;
        }

        /// <summary>Builds a 64-byte IO4 input report with bank 0 holding some ring buttons.</summary>
        /// <param name="pressed">The pressed ring buttons, bits 0 to 7 for A1 to A8.</param>
        /// <param name="p1">Whether the P1 function switch is on.</param>
        /// <returns>The report.</returns>
        internal static byte[] Io4Report(int pressed, bool p1)
        {
            int[] bits = { 2, 3, 0, 15, 14, 13, 12, 11 };
            var word = 0xF80D;
            for (var i = 0; i < 8; i++)
            {
                if ((pressed & (1 << i)) != 0)
                {
                    word &= ~(1 << bits[i]);
                }
            }
            var report = new byte[64];
            report[0] = 1;
            report[29] = (byte)word;
            report[30] = (byte)(word >> 8);
            if (p1)
            {
                report[29] |= 2;
            }
            return report;
        }

        /// <summary>Builds an LED board reply like the Java LedTest: host, source, length, status, command, report, payload, sum.</summary>
        /// <param name="address">The replying node.</param>
        /// <param name="command">The command.</param>
        /// <param name="status">The status.</param>
        /// <param name="report">The report.</param>
        /// <param name="payload">The payload.</param>
        /// <returns>The escaped reply.</returns>
        internal static byte[] Ack(int address, int command, int status, int report, byte[] payload)
        {
            var body = new byte[payload.Length + 6];
            body[0] = 1;
            body[1] = (byte)address;
            body[2] = (byte)(payload.Length + 3);
            body[3] = (byte)status;
            body[4] = (byte)command;
            body[5] = (byte)report;
            payload.CopyTo(body, 6);
            return Encode(body);
        }

        /// <summary>Frames body bytes with the sync byte, escaping and the additive checksum.</summary>
        /// <param name="body">The unescaped body without checksum.</param>
        /// <returns>The escaped frame.</returns>
        internal static byte[] Encode(byte[] body)
        {
            var output = new List<byte> { 0xE0 };
            var sum = 0;
            foreach (var value in body)
            {
                sum = (sum + value) & 255;
                Escape(output, value);
            }
            Escape(output, sum);
            return output.ToArray();
        }

        /// <summary>Removes the sync byte and the escaping of a frame.</summary>
        /// <param name="packet">The escaped frame.</param>
        /// <returns>The body including the checksum.</returns>
        internal static byte[] Decode(byte[] packet)
        {
            var output = new List<byte>();
            for (var i = 1; i < packet.Length; i++)
            {
                var value = packet[i];
                if (value == 0xD0)
                {
                    value = (byte)(packet[++i] + 1);
                }
                output.Add(value);
            }
            return output.ToArray();
        }

        /// <summary>Formats bytes as uppercase hexadecimal.</summary>
        /// <param name="bytes">The bytes.</param>
        /// <returns>The hexadecimal string.</returns>
        internal static string Hex(ReadOnlySpan<byte> bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (var value in bytes)
            {
                builder.Append(value.ToString("X2"));
            }
            return builder.ToString();
        }

        /// <summary>Parses uppercase or lowercase hexadecimal, ignoring spaces.</summary>
        /// <param name="hex">The hexadecimal string.</param>
        /// <returns>The bytes.</returns>
        internal static byte[] FromHex(string hex)
        {
            var digits = hex.Replace(" ", string.Empty);
            var bytes = new byte[digits.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = Convert.ToByte(digits.Substring(i * 2, 2), 16);
            }
            return bytes;
        }

        /// <summary>Returns whether two byte sequences are equal.</summary>
        /// <param name="left">The first sequence.</param>
        /// <param name="right">The second sequence.</param>
        /// <returns>True when equal.</returns>
        internal static bool Same(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        {
            return left.SequenceEqual(right);
        }

        /// <summary>Returns whether two integer sequences are equal.</summary>
        /// <param name="left">The first sequence.</param>
        /// <param name="right">The second sequence.</param>
        /// <returns>True when equal.</returns>
        internal static bool Same(ReadOnlySpan<int> left, ReadOnlySpan<int> right)
        {
            return left.SequenceEqual(right);
        }

        /// <summary>Appends one escaped byte.</summary>
        /// <param name="output">The output.</param>
        /// <param name="value">The byte.</param>
        private static void Escape(List<byte> output, int value)
        {
            if (value == 0xE0 || value == 0xD0)
            {
                output.Add(0xD0);
                output.Add((byte)(value - 1));
            }
            else
            {
                output.Add((byte)value);
            }
        }
    }

    /// <summary>A fake LED board CDC handle that records decoded commands and queues the board's replies.</summary>
    internal sealed class FakeLedTransport : IGeneralLedTransport
    {
        /// <summary>The closed handles.</summary>
        private readonly HashSet<long> _closed = new();

        /// <summary>Gets the escaped commands written, in order.</summary>
        internal List<byte[]> Packets { get; } = new();
        /// <summary>Gets the simulated time of each written command.</summary>
        internal List<long> Times { get; } = new();
        /// <summary>Gets the replies waiting for delivery: the handle and the bytes.</summary>
        internal Queue<(long Handle, byte[] Bytes)> Replies { get; } = new();
        /// <summary>Gets or sets whether the board stays silent.</summary>
        internal bool Silent { get; set; }
        /// <summary>Gets or sets whether opening fails.</summary>
        internal bool FailOpen { get; set; }
        /// <summary>Gets or sets whether replies are delivered one byte at a time.</summary>
        internal bool Fragment { get; set; }
        /// <summary>Gets or sets the reply of a decoded command, replacing the default acknowledgement.</summary>
        internal Func<byte[], byte[]?>? Responder { get; set; }
        /// <summary>Gets the number of successful opens.</summary>
        internal int Opens { get; private set; }
        /// <summary>Gets the number of open attempts.</summary>
        internal int OpenAttempts { get; private set; }
        /// <summary>Gets the latest opened handle.</summary>
        internal long Handle { get; private set; }
        /// <summary>Gets or sets the simulated time.</summary>
        internal long Now { get; set; }

        /// <inheritdoc />
        public long Open()
        {
            OpenAttempts++;
            if (FailOpen)
            {
                return 0;
            }
            Opens++;
            Handle = Opens;
            return Handle;
        }

        /// <summary>Gets the expected reply each written command carried, in order; empty when it carried none.</summary>
        internal List<byte[]> ExpectedReplies { get; } = new();

        /// <inheritdoc />
        public bool Write(long handle, ReadOnlySpan<byte> packet, ReadOnlySpan<byte> expectedReply)
        {
            if (_closed.Contains(handle))
            {
                return false;
            }
            var bytes = packet.ToArray();
            Packets.Add(bytes);
            ExpectedReplies.Add(expectedReply.ToArray());
            Times.Add(Now);
            var body = OniimaiFixtures.Decode(bytes);
            var command = body[3];
            if (Silent || command == 0x7D)
            {
                return true;
            }
            var reply = Responder is null
                ? OniimaiFixtures.Ack(body[0], command, 1, 1,
                    command == 0xF0 ? Encoding.ASCII.GetBytes("15070-04xx") : Array.Empty<byte>())
                : Responder(body);
            if (reply is null)
            {
                return true;
            }
            if (Fragment)
            {
                foreach (var value in reply)
                {
                    Replies.Enqueue((handle, new[] { value }));
                }
            }
            else
            {
                Replies.Enqueue((handle, reply));
            }
            return true;
        }

        /// <inheritdoc />
        public void Close(long handle)
        {
            _closed.Add(handle);
        }

        /// <inheritdoc />
        public void Settled(long handle)
        {
            SettledHandles.Add(handle);
        }

        /// <summary>Gets the handles the session declared settled, in order.</summary>
        internal List<long> SettledHandles { get; } = new();

        /// <summary>Returns whether a handle was closed.</summary>
        /// <param name="handle">The handle.</param>
        /// <returns>True when closed.</returns>
        internal bool IsClosed(long handle)
        {
            return _closed.Contains(handle);
        }
    }

    /// <summary>Runs an <see cref="GeneralLedSession"/> on a simulated millisecond clock with an optional frame producer.</summary>
    internal sealed class LedRig
    {
        /// <summary>The next producer submission time.</summary>
        private long _nextSubmit;
        /// <summary>The replies held back by <see cref="ReplyDelayMs"/>, with their delivery time.</summary>
        private readonly Queue<(long DueAt, long Handle, byte[] Bytes)> _delayed = new();

        /// <summary>Creates a rig at time zero.</summary>
        internal LedRig()
        {
            Session = new GeneralLedSession(Transport);
        }

        /// <summary>Gets the fake board.</summary>
        internal FakeLedTransport Transport { get; } = new();
        /// <summary>Gets the session.</summary>
        internal GeneralLedSession Session { get; }
        /// <summary>Gets the simulated time.</summary>
        internal long Now { get; private set; }
        /// <summary>Gets or sets the frame the producer submits, or null to stop it.</summary>
        internal int[]? Producer { get; set; }
        /// <summary>Gets or sets the producer period in milliseconds.</summary>
        internal long ProducerPeriod { get; set; } = 100;
        /// <summary>Gets or sets how long the board takes to reply to each command, in milliseconds.</summary>
        internal long ReplyDelayMs { get; set; }

        /// <summary>Starts the session.</summary>
        internal void Start()
        {
            Transport.Now = Now;
            Session.Start(Now);
        }

        /// <summary>Advances the clock one millisecond at a time, delivering replies before and after each update.</summary>
        /// <param name="milliseconds">The duration.</param>
        internal void Run(long milliseconds)
        {
            for (var i = 0; i < milliseconds; i++)
            {
                Tick();
            }
        }

        /// <summary>Advances the clock until a condition holds.</summary>
        /// <param name="condition">The condition.</param>
        /// <param name="limit">The longest simulated duration.</param>
        /// <returns>True when the condition held in time.</returns>
        internal bool RunUntil(Func<bool> condition, long limit = 10000)
        {
            for (var i = 0; i < limit && !condition(); i++)
            {
                Tick();
            }
            return condition();
        }

        /// <summary>Returns the latest color written to a physical lamp.</summary>
        /// <param name="index">The LED index.</param>
        /// <returns>The packed color, or -1.</returns>
        internal int Rgb(int index)
        {
            for (var i = Transport.Packets.Count - 1; i >= 0; i--)
            {
                var body = OniimaiFixtures.Decode(Transport.Packets[i]);
                if (body[3] == 0x31 && body[4] == index)
                {
                    return (body[5] << 16) | (body[6] << 8) | body[7];
                }
            }
            return -1;
        }

        /// <summary>Returns the latest decoded command with a command byte.</summary>
        /// <param name="command">The command byte.</param>
        /// <returns>The decoded body, or null.</returns>
        internal byte[]? Last(int command)
        {
            for (var i = Transport.Packets.Count - 1; i >= 0; i--)
            {
                var body = OniimaiFixtures.Decode(Transport.Packets[i]);
                if (body[3] == command)
                {
                    return body;
                }
            }
            return null;
        }

        /// <summary>Runs one simulated millisecond.</summary>
        private void Tick()
        {
            Now++;
            Transport.Now = Now;
            if (Producer is not null && Now >= _nextSubmit)
            {
                Session.SubmitFrame(Producer, Now);
                _nextSubmit = Now + ProducerPeriod;
            }
            Deliver();
            Session.Update(Now);
            Deliver();
        }

        /// <summary>Delivers every queued reply, including replies to commands written meanwhile.</summary>
        private void Deliver()
        {
            while (Transport.Replies.Count > 0 || (_delayed.Count > 0 && _delayed.Peek().DueAt <= Now))
            {
                if (Transport.Replies.Count > 0)
                {
                    var (handle, bytes) = Transport.Replies.Dequeue();
                    if (ReplyDelayMs > 0)
                    {
                        _delayed.Enqueue((Now + ReplyDelayMs, handle, bytes));
                        continue;
                    }
                    Session.Receive(handle, bytes, Now);
                    continue;
                }
                var reply = _delayed.Dequeue();
                Session.Receive(reply.Handle, reply.Bytes, Now);
            }
        }
    }

    /// <summary>A fake IO4 handle that records the ceiling color.</summary>
    internal sealed class FakeCeilingTransport : IGeneralCeilingTransport
    {
        /// <summary>Gets the latest written color.</summary>
        internal int Rgb { get; private set; }
        /// <summary>Gets the number of successful writes.</summary>
        internal int Writes { get; private set; }
        /// <summary>Gets the number of write attempts.</summary>
        internal int Attempts { get; private set; }
        /// <summary>Gets the handle of the latest successful write.</summary>
        internal long LastHandle { get; private set; }
        /// <summary>Gets or sets the handle whose writes fail, or zero.</summary>
        internal long FailingHandle { get; set; }
        /// <summary>Gets the renewal time each write attempt carried, -1 for black, in order.</summary>
        internal List<long> RenewedAt { get; } = new();

        /// <inheritdoc />
        public bool Write(long handle, ReadOnlySpan<byte> report, long renewedAtMs)
        {
            Attempts++;
            RenewedAt.Add(renewedAtMs);
            if (handle == FailingHandle)
            {
                return false;
            }
            Rgb = (report[4] << 16) | (report[6] << 8) | report[8];
            Writes++;
            LastHandle = handle;
            return true;
        }
    }

    /// <summary>Runs an <see cref="GeneralCeilingOutput"/> on a simulated millisecond clock with an optional frame producer.</summary>
    internal sealed class CeilingRig
    {
        /// <summary>The next producer submission time.</summary>
        private long _nextSubmit;

        /// <summary>Gets the fake IO4 handle.</summary>
        internal FakeCeilingTransport Transport { get; } = new();
        /// <summary>Gets the ceiling output.</summary>
        internal GeneralCeilingOutput Output { get; } = new();
        /// <summary>Gets or sets the IO4 handle incarnation, zero for none.</summary>
        internal long Handle { get; set; } = 1;
        /// <summary>Gets the simulated time.</summary>
        internal long Now { get; private set; }
        /// <summary>Gets or sets the frame the producer submits, or null to stop it.</summary>
        internal int[]? Producer { get; set; }
        /// <summary>Gets or sets the producer period in milliseconds.</summary>
        internal long ProducerPeriod { get; set; } = 100;

        /// <summary>Advances the clock one millisecond at a time.</summary>
        /// <param name="milliseconds">The duration.</param>
        internal void Run(long milliseconds)
        {
            for (var i = 0; i < milliseconds; i++)
            {
                Tick();
            }
        }

        /// <summary>Advances the clock until a condition holds.</summary>
        /// <param name="condition">The condition.</param>
        /// <param name="limit">The longest simulated duration.</param>
        /// <returns>True when the condition held in time.</returns>
        internal bool RunUntil(Func<bool> condition, long limit = 10000)
        {
            for (var i = 0; i < limit && !condition(); i++)
            {
                Tick();
            }
            return condition();
        }

        /// <summary>Runs one simulated millisecond.</summary>
        private void Tick()
        {
            Now++;
            if (Producer is not null && Now >= _nextSubmit)
            {
                Output.SubmitFrame(Producer, Now);
                _nextSubmit = Now + ProducerPeriod;
            }
            Output.Update(Handle, Now, Transport);
        }
    }

    /// <summary>Builds USB descriptor fixtures like the Java ControllerProfileRegistryTest.</summary>
    internal static class UsbFixtures
    {
        /// <summary>
        /// The golden version-1 batch: flags Reset | InputOpen, revision 0x0102030405060708, attachment 7, binding 3,
        /// dashboard 9, status 6, cutoff 1000, binding plan 5, then a 9-byte stream record of slot 0 and a 2-byte HID
        /// record of slot 1. Java's batch writer must produce the same bytes.
        /// </summary>
        internal const string GoldenBatchHex =
            "01 0A 3C 00 08 07 06 05 04 03 02 01 07 00 00 00 00 00 00 00 03 00 00 00 00 00 00 00 "
            + "09 00 00 00 00 00 00 00 06 00 00 00 E8 03 00 00 00 00 00 00 02 00 00 00 05 00 00 00 00 00 00 00 "
            + "01 00 00 00 11 00 00 00 00 00 00 00 01 00 00 00 00 00 00 00 DE 03 00 00 00 00 00 00 09 00 00 00 "
            + "28 00 00 00 00 00 00 00 29 "
            + "02 01 00 00 12 00 00 00 00 00 00 00 02 00 00 00 00 00 00 00 E3 03 00 00 00 00 00 00 02 00 00 00 "
            + "01 02";

        /// <summary>
        /// The golden version-1 key overflow batch: 129 owned key events overflowed Java's 128-event key queue, so the
        /// queued events were replaced by one key state record. Flags Reset | InputOpen | RecordsDropped, attachment 7,
        /// binding 3, dashboard 9, status 6, cutoff 1000, no binding plan, then a key state record of slot 255 with
        /// sequence 129, capture 228 and the four-byte little-endian held mask of managed button slot 5. Java's batch
        /// writer must produce the same bytes.
        /// </summary>
        internal const string GoldenKeyStateBatchHex =
            "01 0B 3C 00 00 00 00 00 00 00 00 00 07 00 00 00 00 00 00 00 03 00 00 00 00 00 00 00 "
            + "09 00 00 00 00 00 00 00 06 00 00 00 E8 03 00 00 00 00 00 00 01 00 00 00 00 00 00 00 00 00 00 00 "
            + "09 FF 00 00 00 00 00 00 00 00 00 00 81 00 00 00 00 00 00 00 E4 00 00 00 00 00 00 00 04 00 00 00 "
            + "20 00 00 00";

        /// <summary>Creates an IN endpoint at address 0x81.</summary>
        /// <param name="type">The transfer type.</param>
        /// <returns>The endpoint.</returns>
        internal static AndroidUsbEndpointDescriptor In(int type)
        {
            return new AndroidUsbEndpointDescriptor(0x81, type, 64);
        }

        /// <summary>Creates an OUT endpoint at address 0x01.</summary>
        /// <param name="type">The transfer type.</param>
        /// <returns>The endpoint.</returns>
        internal static AndroidUsbEndpointDescriptor Out(int type)
        {
            return new AndroidUsbEndpointDescriptor(0x01, type, 64);
        }

        /// <summary>Creates a HID interface.</summary>
        /// <param name="id">The interface number.</param>
        /// <param name="name">The interface string, or null.</param>
        /// <param name="reports">The report layout, or null.</param>
        /// <param name="endpoints">The endpoints.</param>
        /// <returns>The interface.</returns>
        internal static AndroidUsbInterfaceDescriptor Hid(int id, string? name, AndroidUsbHidReportLayout? reports,
                                                          params AndroidUsbEndpointDescriptor[] endpoints)
        {
            return new AndroidUsbInterfaceDescriptor(id, 0, 3, 0, 0, name, -1, reports, endpoints);
        }

        /// <summary>Creates a CDC ACM control interface.</summary>
        /// <param name="id">The interface number.</param>
        /// <param name="name">The interface string, or null.</param>
        /// <param name="data">The union data interface, or -1.</param>
        /// <returns>The interface.</returns>
        internal static AndroidUsbInterfaceDescriptor Cdc(int id, string? name, int data)
        {
            return new AndroidUsbInterfaceDescriptor(id, 0, 2, 2, 1, name, data, null, new[] { In(3) });
        }

        /// <summary>Creates a CDC data interface with bulk IN and OUT.</summary>
        /// <param name="id">The interface number.</param>
        /// <returns>The interface.</returns>
        internal static AndroidUsbInterfaceDescriptor Data(int id)
        {
            return new AndroidUsbInterfaceDescriptor(id, 0, 10, 0, 0, null, -1, null, new[] { In(2), Out(2) });
        }

        /// <summary>The interfaces of the recorded onii-mai controller.</summary>
        /// <param name="names">Whether the interface strings are known.</param>
        /// <returns>The interfaces.</returns>
        internal static List<AndroidUsbInterfaceDescriptor> OniimaiInterfaces(bool names)
        {
            return new List<AndroidUsbInterfaceDescriptor>
            {
                Hid(0, names ? "I/O CONTROL BD;15257;01;90;1831;6679A;00;GOUT=14_ADIN=8,E_ROTIN=4_COININ=2_SWIN=2,E_UQ1=41,6;" : null,
                    null, In(3), Out(3)),
                Hid(1, names ? "onii-mai Keyboard" : null, null, In(3)),
                Hid(2, names ? "onii-mai NFC" : null, null, In(3)),
                Cdc(3, names ? "onii-mai Touch" : null, 4),
                Data(4),
                Cdc(5, names ? "onii-mai LED" : null, 6),
                Data(6),
                Cdc(7, names ? "onii-mai Command" : null, 8),
                Data(8),
            };
        }

        /// <summary>The recorded onii-mai controller: SEGA, "onii-mai controller", IO4-mode 3235:33.</summary>
        /// <param name="path">The device path.</param>
        /// <param name="permitted">Whether the permission is granted; the device strings are known only then.</param>
        /// <param name="names">Whether the interface strings are known.</param>
        /// <param name="attachment">The attachment token.</param>
        /// <param name="denied">Whether the permission was denied during this attachment.</param>
        /// <returns>The device.</returns>
        internal static AndroidUsbDeviceDescriptor Oniimai(string path, bool permitted, bool names, long attachment = 1,
                                                           bool denied = false)
        {
            return new AndroidUsbDeviceDescriptor(attachment, path, 3235, 33, permitted ? "SEGA" : null,
                permitted ? "onii-mai controller" : null, permitted, denied, OniimaiInterfaces(names));
        }

        /// <summary>Creates a device.</summary>
        /// <param name="path">The device path.</param>
        /// <param name="vendorId">The vendor ID.</param>
        /// <param name="productId">The product ID.</param>
        /// <param name="manufacturer">The manufacturer string, or null.</param>
        /// <param name="product">The product string, or null.</param>
        /// <param name="permitted">Whether the permission is granted.</param>
        /// <param name="interfaces">The interfaces.</param>
        /// <returns>The device.</returns>
        internal static AndroidUsbDeviceDescriptor Device(string path, int vendorId, int productId, string? manufacturer,
                                                          string? product, bool permitted,
                                                          List<AndroidUsbInterfaceDescriptor> interfaces)
        {
            return new AndroidUsbDeviceDescriptor(1, path, vendorId, productId, manufacturer, product, permitted, false, interfaces);
        }

        /// <summary>Creates a Maimoller device without strings.</summary>
        /// <param name="path">The device path.</param>
        /// <param name="permitted">Whether the permission is granted.</param>
        /// <param name="interfaces">The interfaces.</param>
        /// <returns>The device.</returns>
        internal static AndroidUsbDeviceDescriptor Maimoller(string path, bool permitted,
                                                             params AndroidUsbInterfaceDescriptor[] interfaces)
        {
            return Maimoller(path, permitted, 1, interfaces);
        }

        /// <summary>Creates a Maimoller device without strings.</summary>
        /// <param name="path">The device path.</param>
        /// <param name="permitted">Whether the permission is granted.</param>
        /// <param name="attachment">The attachment token.</param>
        /// <param name="interfaces">The interfaces.</param>
        /// <returns>The device.</returns>
        internal static AndroidUsbDeviceDescriptor Maimoller(string path, bool permitted, long attachment,
                                                             params AndroidUsbInterfaceDescriptor[] interfaces)
        {
            return new AndroidUsbDeviceDescriptor(attachment, path, 0x0E8F, 0x1224, null, null, permitted, false, interfaces);
        }

        /// <summary>A Dao report layout: report ID 1 when numbered, a 7-byte input and a 25-byte output payload.</summary>
        /// <param name="numbered">Whether report IDs are declared.</param>
        /// <returns>The layout.</returns>
        internal static AndroidUsbHidReportLayout DaoLayout(bool numbered)
        {
            var id = numbered ? 1 : 0;
            return new AndroidUsbHidReportLayout(numbered, new[] { new AndroidUsbHidReport(id, 7) },
                new[] { new AndroidUsbHidReport(id, 25) });
        }

        /// <summary>Builds an 8-byte Dao input report.</summary>
        /// <param name="reportId">The report ID slot.</param>
        /// <param name="sensorsA">The A1 to A8 sensor byte.</param>
        /// <param name="ring">The ring button byte.</param>
        /// <returns>The report.</returns>
        internal static byte[] DaoReport(byte reportId, byte sensorsA, byte ring)
        {
            return new byte[] { reportId, sensorsA, 0, 0, 0, 0, ring, 0 };
        }
    }

    /// <summary>A minimal profile for registry ordering tests.</summary>
    internal sealed class StubProfile : IAndroidUsbControllerProfile
    {
        /// <summary>Creates a profile.</summary>
        /// <param name="id">The identifier.</param>
        internal StubProfile(string id)
        {
            Id = id;
        }

        /// <inheritdoc />
        public string Id { get; }

        /// <inheritdoc />
        public IReadOnlyList<AndroidUsbCandidateRule> CandidateRules { get; } = new[] { AndroidUsbCandidateRule.ForDevice(1, 1) };

        /// <inheritdoc />
        public AndroidUsbProfileMatch Match(AndroidUsbDeviceDescriptor device, AndroidUsbInputMode inputMode)
        {
            return AndroidUsbProfileMatch.Unsupported;
        }
    }

    /// <summary>Records the output operations of a driver.</summary>
    internal sealed class RecordingSink : IAndroidUsbOutputSink
    {
        /// <summary>Gets the slots of the submitted payloads.</summary>
        internal List<int> Slots { get; } = new();
        /// <summary>Gets the handles of the submitted payloads.</summary>
        internal List<long> Handles { get; } = new();
        /// <summary>Gets the submitted payloads.</summary>
        internal List<byte[]> Payloads { get; } = new();
        /// <summary>Gets or sets whether payloads are accepted.</summary>
        internal bool Accept { get; set; } = true;

        /// <summary>Gets the renewal times passed to <see cref="Renew"/>.</summary>
        internal List<long> Renewals { get; } = new();
        /// <summary>Gets the game renewal time of each submitted payload, -1 for one submitted without it.</summary>
        internal List<long> FrameRenewals { get; } = new();

        /// <inheritdoc />
        public bool Submit(int slot, long handle, ReadOnlySpan<byte> payload)
        {
            Slots.Add(slot);
            Handles.Add(handle);
            Payloads.Add(payload.ToArray());
            FrameRenewals.Add(-1);
            return Accept;
        }

        /// <inheritdoc />
        public bool SubmitFrame(int slot, long handle, ReadOnlySpan<byte> payload, long renewedAtMs)
        {
            Slots.Add(slot);
            Handles.Add(handle);
            Payloads.Add(payload.ToArray());
            FrameRenewals.Add(renewedAtMs);
            return Accept;
        }

        /// <inheritdoc />
        public bool Renew(int slot, long handle, long renewedAtMs)
        {
            Renewals.Add(renewedAtMs);
            return Accept;
        }
    }

    /// <summary>Feeds encoded batches to a driver through <see cref="AndroidUsbBatchDispatcher"/>.</summary>
    internal sealed class DriverRig
    {
        /// <summary>The binding generation of the rig's driver.</summary>
        internal const long Binding = 1;

        /// <summary>The next record sequence number.</summary>
        private long _sequence = 100;
        /// <summary>The latest batch cutoff.</summary>
        private long _cutoff;

        /// <summary>Creates a rig.</summary>
        /// <param name="driver">The driver.</param>
        internal DriverRig(IAndroidUsbDriver driver)
        {
            Driver = driver;
        }

        /// <summary>Gets the driver.</summary>
        internal IAndroidUsbDriver Driver { get; }
        /// <summary>Gets the game input.</summary>
        internal AndroidControllerInputState Input { get; } = new();

        /// <summary>Returns open gameplay ingress plus extra flags.</summary>
        /// <param name="extra">The extra flags.</param>
        /// <returns>The flags.</returns>
        internal static AndroidUsbBatchFlags Open(AndroidUsbBatchFlags extra = AndroidUsbBatchFlags.None)
        {
            return AndroidUsbBatchFlags.InputOpen | extra;
        }

        /// <summary>Creates an onii-mai rig with touch handle 1 and IO4 handle 2, armed by neutral reports at time zero.</summary>
        /// <returns>The rig.</returns>
        internal static DriverRig ArmedOniimai()
        {
            var rig = new DriverRig(new GeneralAndroidUsbDriver(true, false));
            rig.OpenChannels((GeneralAndroidUsbBinding.TouchSlot, 1), (GeneralAndroidUsbBinding.Io4Slot, 2));
            rig.Apply(Open(), w => w.Add(AndroidUsbRecordKind.StreamData, 0, 1, 1, 0, OniimaiFixtures.TouchFrame(0))
                .Add(AndroidUsbRecordKind.HidReport, 1, 2, 1, 0, OniimaiFixtures.Io4Report(0, false)), Binding, 0);
            return rig;
        }

        /// <summary>Applies a batch that opens channels.</summary>
        /// <param name="channels">The slots and handles.</param>
        internal void OpenChannels(params (int Slot, long Handle)[] channels)
        {
            Apply(Open(), w =>
            {
                foreach (var (slot, handle) in channels)
                {
                    w.Add(AndroidUsbRecordKind.Opened, slot, handle, 0, _cutoff, Array.Empty<byte>());
                }
            });
        }

        /// <summary>Applies a batch with one touch frame of the touch slot.</summary>
        /// <param name="handle">The touch handle.</param>
        /// <param name="sensors">The held sensors.</param>
        /// <param name="captureMs">The capture time, also the cutoff.</param>
        internal void Touch(long handle, long sensors, long captureMs)
        {
            Apply(Open(), w => w.Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, handle, _sequence++,
                captureMs, OniimaiFixtures.TouchFrame(sensors)), Binding, captureMs);
        }

        /// <summary>Applies a batch without records.</summary>
        /// <param name="flags">The batch flags.</param>
        /// <param name="binding">The binding generation of the batch.</param>
        /// <param name="cutoffMs">The cutoff, or -1 to keep the previous one.</param>
        /// <returns>True when applied.</returns>
        internal bool Apply(AndroidUsbBatchFlags flags, long binding = Binding, long cutoffMs = -1)
        {
            return Apply(flags, _ => { }, binding, cutoffMs);
        }

        /// <summary>Applies a batch.</summary>
        /// <param name="flags">The batch flags.</param>
        /// <param name="records">Writes the records.</param>
        /// <param name="binding">The binding generation of the batch.</param>
        /// <param name="cutoffMs">The cutoff, or -1 to keep the previous one.</param>
        /// <returns>True when applied.</returns>
        internal bool Apply(AndroidUsbBatchFlags flags, Action<AndroidUsbBatchWriter> records, long binding = Binding,
                            long cutoffMs = -1)
        {
            if (cutoffMs >= 0)
            {
                _cutoff = cutoffMs;
            }
            var writer = new AndroidUsbBatchWriter();
            records(writer);
            var batch = writer.ToArray(flags, 1, 1, binding, 0, 6, _cutoff);
            return AndroidUsbBatchDispatcher.Apply(Driver, Binding, Input, batch, out _);
        }
    }
}
