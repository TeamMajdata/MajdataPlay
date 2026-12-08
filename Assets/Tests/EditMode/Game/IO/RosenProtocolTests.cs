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
    /// selection, plan, batch and driver contracts. The cases mirror Tools/Tests/Modules/IOValidation (RosenProtocolChecks
    /// and AndroidUsbProfileChecks), which port the Java ProtocolTest, LedTest, LedOutputTest, Io4OutputTest,
    /// CeilingOutputTest, LightingHeartbeatTest and ControllerProfileRegistryTest; the lighting state machines run on a
    /// simulated millisecond clock, so no case sleeps.
    /// </summary>
    public class RosenProtocolTests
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
            for (var zone = 0; zone < RosenProtocol.TouchSensorCount; zone++)
            {
                var parser = new RosenTouchStreamParser();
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
                var parser = new RosenTouchStreamParser();
                var frames = OniimaiFixtures.ReadTouch(parser, packet.AsSpan(0, split));
                frames.AddRange(OniimaiFixtures.ReadTouch(parser, packet.AsSpan(split)));
                Check(frames.Count == 1 && frames[0] == mask, $"Touch frame split at {split}");
            }
            var stream = new List<byte>();
            stream.AddRange(OniimaiFixtures.TouchFrame(1));
            stream.AddRange(OniimaiFixtures.TouchFrame(0));
            stream.AddRange(OniimaiFixtures.TouchFrame(RosenProtocol.TouchSensorMask));
            var all = OniimaiFixtures.ReadTouch(new RosenTouchStreamParser(), stream.ToArray());
            Check(all.Count == 3 && all[0] == 1 && all[1] == 0 && all[2] == RosenProtocol.TouchSensorMask,
                "Concatenated touch frames decode in order");
        }

        /// <summary>Malformed frames are rejected and the parser resynchronizes on the next start byte.</summary>
        [Test]
        public void OniimaiTouchMalformed()
        {
            var parser = new RosenTouchStreamParser();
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
            Check(OniimaiFixtures.Hex(RosenProtocol.EncodeLedCommand(17, 0x31, new byte[] { 3, 255, 255, 255 }))
                == "E01101053103FFFFFF48", "Published Mai2LED single LED vector");
            Check(OniimaiFixtures.Hex(RosenProtocol.EncodeLedCommand(17, 0x39, new byte[] { 0xD0, 0xD0, 255 }))
                == "E011010439D0CFD0CFFFEE", "Published Mai2LED escape vector");
            Check(OniimaiFixtures.Hex(RosenProtocol.EncodeLedCommand(17, 0x3C, Array.Empty<byte>())) == "E01101013C4F",
                "Published LED update vector");
            Check(OniimaiFixtures.Same(RosenProtocol.EncodeLedReply(17, 0xF0, 1, 1, new byte[] { 0xD0, 0xE0 }),
                OniimaiFixtures.Ack(17, 0xF0, 1, 1, new byte[] { 0xD0, 0xE0 })), "Reply encoder matches the independent ACK builder");
            Check(Throws<ArgumentOutOfRangeException>(() => RosenProtocol.EncodeLedCommand(0, 0x31, Array.Empty<byte>())),
                "Node 0 is rejected");
            Check(Throws<ArgumentOutOfRangeException>(() => RosenProtocol.EncodeLedCommand(17, 0x31, new byte[255])),
                "Payloads over 254 bytes are rejected");
            var longest = RosenProtocol.EncodeLedCommand(255, 0xE0, Fill(254, 0xE0));
            Check(longest.Length <= RosenProtocol.LedMaxEncodedLength, "The longest escaped command fits the bound");
        }

        /// <summary>Replies are validated across chunk boundaries: checksum, destination, escaping and payload.</summary>
        [Test]
        public void OniimaiLedReplyParsing()
        {
            var ack = new byte[] { 0xE0, 1, 17, 3, 1, 0x3C, 1, 0x53 };
            var parser = new RosenLedReplyParser();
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
            Check(RosenProtocol.TryDecodeIo4(io4, 0, out var buttons) && buttons == 0, "IO4 active-low idle");
            io4[29] &= unchecked((byte)~4);
            Check(RosenProtocol.TryDecodeIo4(io4, 0, out buttons) && buttons == 1, "IO4 button 1");
            Check(!RosenProtocol.TryDecodeIo4(new byte[16], 0, out buttons) && buttons == 0, "Unknown HID report not guessed");
            var wrongId = OniimaiFixtures.Io4Report(0, false);
            wrongId[0] = 2;
            Check(!RosenProtocol.TryDecodeIo4(wrongId, 0, out _), "IO4 report ID 2 is rejected");
            io4 = OniimaiFixtures.Io4Report(0, false);
            Check(RosenProtocol.TryDecodeIo4(io4, 0, out buttons) && (buttons & 256) == 0, "IO4 P1 idle");
            io4[29] |= 2;
            Check(RosenProtocol.TryDecodeIo4(io4, 0, out buttons) && buttons == 256, "IO4 P1 active high independent of button bank");
            io4[29] &= unchecked((byte)~2);
            Check(RosenProtocol.TryDecodeIo4(io4, 0, out buttons) && buttons == 0, "IO4 P1 release");
            io4[29] |= 64;
            Check(RosenProtocol.TryDecodeIo4(io4, 0, out buttons) && (buttons & 256) == 0, "IO4 P2 is not P1");
            for (var i = 0; i < 8; i++)
            {
                Check(RosenProtocol.TryDecodeIo4(OniimaiFixtures.Io4Report(1 << i, false), 0, out buttons) && buttons == 1 << i,
                    $"IO4 ring button {i + 1}");
            }
            Check(Throws<ArgumentOutOfRangeException>(() => RosenProtocol.TryDecodeIo4(io4, 2, out _)), "IO4 bank 2 is rejected");
        }

        /// <summary>Game-to-physical lamp mapping, brightness rounding, the FET level and LED index validation.</summary>
        [Test]
        public void OniimaiLedMapping()
        {
            var colors = new[] { 0xFF0000, 0x00FF00, 0x0000FF, 0x123456, 0xD0E001, 0xFFFFFF, 0, 0xABCDEF, 0x805030 };
            var frame = new int[9];
            RosenProtocol.MapRingFrame(colors, 100, 0, false, frame);
            Check(OniimaiFixtures.Same(frame.AsSpan(0, 8), colors.AsSpan(0, 8)), "default button ordering");
            foreach (var reverse in new[] { false, true })
            {
                for (var rotation = 0; rotation < 8; rotation++)
                {
                    RosenProtocol.MapRingFrame(colors, 100, rotation, reverse, frame);
                    for (var i = 0; i < 8; i++)
                    {
                        var lamp = (((rotation + (reverse ? -i : i)) % 8) + 8) % 8;
                        Check(frame[lamp] == colors[i], "mapping bijection");
                    }
                }
            }
            RosenProtocol.MapRingFrame(colors, 100, -9, false, frame);
            Check(frame[7] == colors[0], "negative rotations wrap");
            Check(RosenProtocol.ScaleColor(0xFF8040, 50) == 0x804020, "rounded brightness");
            Check(RosenProtocol.ScaleColor(0xFFFFFF, -1) == 0, "clamp dark");
            Check(RosenProtocol.ScaleColor(0xABCDEF, 101) == 0xABCDEF, "clamp bright");
            RosenProtocol.MapRingFrame(colors, 50, 0, false, frame);
            Check(frame[8] == 64, "ring luminance to FET");
            var payload = new byte[4];
            for (var i = 0; i < 32; i++)
            {
                RosenProtocol.EncodeLedColor(i, 0xD0E0FF, payload);
                Check(payload[0] == i && payload[1] == 0xD0 && payload[2] == 0xE0 && payload[3] == 0xFF, "valid indices");
            }
            Check(Throws<ArgumentOutOfRangeException>(() => RosenProtocol.EncodeLedColor(32, 0, new byte[4])), "invalid LED range");
            Check(RosenProtocol.IsLedBoardIdentity(Encoding.ASCII.GetBytes("15070-04xx"))
                && !RosenProtocol.IsLedBoardIdentity(Encoding.ASCII.GetBytes("15070-0"))
                && !RosenProtocol.IsLedBoardIdentity(Encoding.ASCII.GetBytes("15070-05")), "LED board identity");
        }

        /// <summary>The IO4 ceiling report layout, following whowechina/mai_pico firmware/src/hid.c.</summary>
        [Test]
        public void OniimaiCeilingReport()
        {
            var frame = new byte[64];
            RosenProtocol.EncodeCeilingReport(0x12D0E0, frame);
            Check(OniimaiFixtures.Same(frame.AsSpan(0, 10), new byte[] { 0x10, 0x41, 0xFC, 0, 0x12, 0x12, 0xD0, 0xD0, 0xE0, 0xE0 }),
                "published RGB report layout, both players, no CDC escaping");
            for (var i = 10; i < 64; i++)
            {
                Check(frame[i] == 0, $"reserved byte {i}");
            }
            var argb = new byte[64];
            RosenProtocol.EncodeCeilingReport(unchecked((int)0xFF12D0E0), argb);
            Check(OniimaiFixtures.Same(frame, argb), "ARGB alpha ignored");
            var r = new byte[64];
            var g = new byte[64];
            var b = new byte[64];
            for (var value = 0; value < 256; value++)
            {
                RosenProtocol.EncodeCeilingReport(value << 16, r);
                RosenProtocol.EncodeCeilingReport(value << 8, g);
                RosenProtocol.EncodeCeilingReport(value, b);
                Check(r[4] == value && r[5] == value && r[6] == 0 && r[8] == 0, $"red {value}");
                Check(g[6] == value && g[7] == value && g[4] == 0 && g[8] == 0, $"green {value}");
                Check(b[8] == value && b[9] == value && b[4] == 0 && b[6] == 0, $"blue {value}");
            }
            r[0] = 0;
            RosenProtocol.EncodeCeilingReport(0, r);
            Check(r[0] == 0x10 && r[4] == 0, "a reused buffer is rewritten completely");
            Check(Throws<ArgumentException>(() => RosenProtocol.EncodeCeilingReport(0, new byte[63])), "ceiling reports are 64 bytes");
        }

        /// <summary>The ceiling color is the rounded mean of the ring lamps, independent of the cabinet light.</summary>
        [Test]
        public void OniimaiCeilingMix()
        {
            var frame = new int[9];
            Array.Fill(frame, 0xFF0000);
            frame[8] = 0xFFFFFF;
            Check(RosenProtocol.CeilingColor(frame) == 0xFF0000, "cabinet white does not wash out speaker RGB");
            for (var i = 4; i < 8; i++)
            {
                frame[i] = 0x0000FF;
            }
            Check(RosenProtocol.CeilingColor(frame) == 0x800080, "equal red and blue lamps mix to purple");
            Array.Fill(frame, 0);
            frame[8] = 0xFFFFFF;
            Check(RosenProtocol.CeilingColor(frame) == 0, "all button lamps off clears RGB independently of FET");
            Check(Throws<ArgumentException>(() => RosenProtocol.CeilingColor(new int[8])), "ceiling mix needs nine colors");
        }

        /// <summary>The fixed terminal blackout carries the exact acknowledgement of every step.</summary>
        [Test]
        public void OniimaiTerminalBlackout()
        {
            var steps = RosenProtocol.CreateTerminalBlackout(17, 0, false);
            Check(steps.Count == 9, "the ring blackout is eight lamps and the commit");
            for (var i = 0; i < 8; i++)
            {
                var body = OniimaiFixtures.Decode(steps[i].Packet);
                Check(body[3] == 0x31 && body[4] == i && body[5] == 0 && body[6] == 0 && body[7] == 0, $"blackout lamp {i}");
            }
            Check(OniimaiFixtures.Decode(steps[8].Packet)[3] == 0x3C, "blackout commit");
            var parser = new RosenLedReplyParser();
            foreach (var step in steps)
            {
                Check(OniimaiFixtures.Same(step.ExpectedReply, OniimaiFixtures.Ack(17, step.Command, 1, 1, Array.Empty<byte>())),
                    "the expected blackout ACK is the complete success reply");
                var reply = new ReadOnlySpan<byte>(step.ExpectedReply);
                Check(parser.TryRead(ref reply, out var parsed) && parsed.IsSuccess && parsed.Command == step.Command
                    && parsed.Source == 17, "the expected blackout ACK parses");
            }
            var cabinet = RosenProtocol.CreateTerminalBlackout(17, 0, true);
            var last = OniimaiFixtures.Decode(cabinet[9].Packet);
            Check(cabinet.Count == 10 && last[3] == 0x39 && last[4] == 0 && last[5] == 0 && last[6] == 0,
                "an enabled cabinet light is switched off last");
            Check(RosenAndroidUsbDriver.CabinetLightEnabled, "the shipped profile drives the cabinet light");
            Check(Throws<ArgumentOutOfRangeException>(() => RosenProtocol.CreateTerminalBlackout(17, 25, false)),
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
            Check(rig.RunUntil(() => rig.Rgb(1) == 0x800000 && rig.Rgb(0) == RosenProtocol.ScaleColor(0x112233, 50)),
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
                spaced &= commits[i] - commits[i - 1] >= RosenLedSession.FrameIntervalMs;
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
                interval &= probes[i] - probes[i - 1] >= RosenLedSession.HealthProbeIntervalMs
                    && probes[i] - probes[i - 1] < RosenLedSession.HealthProbeIntervalMs + 40;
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
            Check(stale.RunUntil(() => stale.Rgb(0) == 0) && stale.Now - submitted >= RosenLedSession.FreshnessMs
                && stale.Now - submitted < RosenLedSession.FreshnessMs + 40, "an unrenewed frame goes dark after one second");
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
            Check(rig.RunUntil(() => rig.Output.State == RosenCeilingOutput.StateFailed), "output failure is reported");
            var failedAt = rig.Transport.Attempts;
            rig.Run(1990);
            Check(rig.Transport.Attempts == failedAt, "a failed ceiling write waits 2 s before retrying");
            Check(!rig.Output.IsReady, "a failed ceiling is not ready");
            rig.Handle = 2;
            rig.Output.SubmitFrame(frame, rig.Now);
            Check(rig.RunUntil(() => rig.Transport.Rgb == 0x204080 && rig.Transport.LastHandle == 2),
                "new IO4 handle restores latest colour");
            rig.Handle = 0;
            Check(rig.RunUntil(() => rig.Output.State == RosenCeilingOutput.StateWaiting), "no IO4 handle is reported as waiting");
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

        /// <summary>
        /// Every bit of every IO4 report byte, on an idle and an all-set background and at every report length around
        /// the minimum, decodes to exactly the button slots the upstream desktop button ring published, for both
        /// players and unexpected player indices; a report the upstream device ignored is rejected.
        /// </summary>
        [Test]
        public void RosenDesktopIo4EveryBitParity()
        {
            string? failure = null;
            var cases = 0;
            foreach (var player in new[] { 1, 2, 0, 3 })
            {
                foreach (var length in new[] { 0, 1, 26, 27, 30, 31, 32, 33, 34, 64 })
                {
                    foreach (var background in new byte[] { 0x00, 0xFF })
                    {
                        failure ??= DesktopIo4Mismatch(Fill(length, background), player);
                        cases++;
                        for (var index = 0; index < length; index++)
                        {
                            for (var bit = 0; bit < 8; bit++)
                            {
                                var report = Fill(length, background);
                                report[index] ^= (byte)(1 << bit);
                                failure ??= DesktopIo4Mismatch(report, player);
                                cases++;
                            }
                        }
                    }
                }
            }
            Check(failure is null, failure ?? string.Empty);
            Check(cases == 17872, $"every IO4 bit was compared ({cases})");
        }

        /// <summary>
        /// Every value of the player's button word, with the bank 0 word and the Service byte varied alongside, and
        /// random reports of every length decode exactly like the upstream desktop button ring.
        /// </summary>
        [Test]
        public void RosenDesktopIo4WordAndRandomParity()
        {
            string? failure = null;
            foreach (var player in new[] { 1, 2 })
            {
                var report = new byte[player == 1 ? 31 : 33];
                var offset = player == 1 ? 29 : 31;
                for (var word = 0; word <= 0xFFFF; word++)
                {
                    report[offset] = (byte)word;
                    report[offset + 1] = (byte)(word >> 8);
                    report[26] = (byte)(word >> 3);
                    if (player == 2)
                    {
                        report[29] = (byte)(word * 7);
                        report[30] = (byte)(word >> 5);
                    }
                    failure ??= DesktopIo4Mismatch(report, player);
                }
            }
            var random = new System.Random(20261208);
            for (var i = 0; i < 20000; i++)
            {
                var report = new byte[random.Next(0, 65)];
                random.NextBytes(report);
                failure ??= DesktopIo4Mismatch(report, 1 + (i % 2));
            }
            Check(failure is null, failure ?? string.Empty);
        }

        /// <summary>
        /// The golden desktop IO4 layout, independent of both decoders: each ring button is its active-low bit in the
        /// player's bank (report bytes 29 and 30, or 31 and 32); Test is byte 30 bit 1, P1 byte 29 bit 1, Service byte
        /// 26 bit 0 and P2 byte 29 bit 6 for either player; a report shorter than 31 (33 for player 2) bytes is ignored.
        /// </summary>
        [Test]
        public void RosenDesktopIo4GoldenSlots()
        {
            var ring = new (int Byte, int Mask)[]
            {
                (0, 0x04), (0, 0x08), (0, 0x01), (1, 0x80), (1, 0x40), (1, 0x20), (1, 0x10), (1, 0x08),
            };
            var functions = new (int Slot, int Byte, int Mask)[]
            {
                (8, 30, 0x02), (9, 29, 0x02), (10, 26, 0x01), (11, 29, 0x40),
            };
            var slots = new bool[RosenProtocol.ButtonSlotCount];
            foreach (var player in new[] { 1, 2 })
            {
                var first = player == 1 ? 29 : 31;
                var idle = new byte[first + 2];
                idle[first] = 0xFF;
                idle[first + 1] = 0xFF;
                idle[29] &= unchecked((byte)~0x42);
                idle[30] &= unchecked((byte)~0x02);
                Check(RosenProtocol.TryDecodeIo4Slots(idle, player, slots) && OnlySlot(slots, -1), $"P{player} idle report");
                for (var i = 0; i < ring.Length; i++)
                {
                    var report = (byte[])idle.Clone();
                    report[first + ring[i].Byte] &= unchecked((byte)~ring[i].Mask);
                    Check(RosenProtocol.TryDecodeIo4Slots(report, player, slots) && OnlySlot(slots, i), $"P{player} BA{i + 1}");
                }
                foreach (var (slot, index, mask) in functions)
                {
                    var report = (byte[])idle.Clone();
                    report[index] |= (byte)mask;
                    Check(RosenProtocol.TryDecodeIo4Slots(report, player, slots) && OnlySlot(slots, slot),
                        $"P{player} function slot {slot}");
                }
                Array.Fill(slots, true);
                Check(!RosenProtocol.TryDecodeIo4Slots(idle.AsSpan(0, idle.Length - 1), player, slots) && Array.TrueForAll(slots, s => s),
                    $"P{player} short report is ignored and leaves the slots unchanged");
            }
            var otherBank = new byte[33];
            otherBank[31] = 0xFF;
            otherBank[32] = 0xFF;
            Check(RosenProtocol.TryDecodeIo4Slots(otherBank, 2, slots) && OnlySlot(slots, -1), "P2 ignores the bank of P1");
            Check(RosenProtocol.TryDecodeIo4Slots(otherBank, 3, slots) && OnlySlot(slots, -1),
                "An unexpected player index decodes no ring button");
            Check(Throws<ArgumentException>(() => RosenProtocol.TryDecodeIo4Slots(otherBank, 1, new bool[11])),
                "The slot buffer must hold every button slot");
        }

        /// <summary>
        /// Every one of the 35 desktop touch slots, alone and with all others set, decodes from a frame read one byte
        /// at a time exactly like the upstream desktop touch panel; the validating parser reads the same 34 sensors.
        /// </summary>
        [Test]
        public void RosenDesktopTouchEverySlotParity()
        {
            const long allSlots = (1L << 35) - 1;
            for (var slot = 0; slot < RosenProtocol.TouchSlotCount; slot++)
            {
                foreach (var expected in new[] { 1L << slot, allSlots & ~(1L << slot) })
                {
                    var frame = DesktopTouchFrame(expected);
                    var upstream = new UpstreamRosenDesktop.TouchPanel();
                    var parser = new RosenTouchStreamParser(validateBody: false);
                    var frames = new List<long>();
                    foreach (var value in frame)
                    {
                        var chunk = new ReadOnlySpan<byte>(new[] { value });
                        upstream.Parse(chunk);
                        while (parser.TryRead(ref chunk, out var slots))
                        {
                            frames.Add(slots);
                        }
                    }
                    Check(frames.Count == 1 && frames[0] == expected && upstream.Frames.Count == 1 && upstream.Frames[0] == expected,
                        $"Desktop touch slot {slot} ({expected:X9})");
                    var states = new bool[RosenProtocol.TouchSlotCount];
                    RosenProtocol.UnpackTouchSlots(frames[0], states);
                    Check(states[slot] == ((expected & (1L << slot)) != 0) && states.Length == 35, $"Desktop touch slot {slot} unpacks");
                    var strict = OniimaiFixtures.ReadTouch(new RosenTouchStreamParser(), frame);
                    Check(strict.Count == 1 && (strict[0] & RosenProtocol.TouchSensorMask) == (expected & RosenProtocol.TouchSensorMask),
                        $"Validating touch parser slot {slot}");
                }
            }
        }

        /// <summary>
        /// Every byte value at every body and end position, including the delimiters and bytes above 31, frames and
        /// decodes exactly like the upstream desktop touch panel, read whole and one byte at a time, and the next
        /// frame still decodes.
        /// </summary>
        [Test]
        public void RosenDesktopTouchEveryBodyByteParity()
        {
            string? failure = null;
            var next = DesktopTouchFrame(1L << 34);
            for (var position = 1; position < RosenProtocol.TouchFrameLength; position++)
            {
                for (var value = 0; value < 256; value++)
                {
                    var frame = DesktopTouchFrame(0x2AAAAAAAAL);
                    frame[position] = (byte)value;
                    var stream = Concat(frame, next);
                    failure ??= DesktopTouchMismatch(stream, new[] { stream.Length }, null);
                    failure ??= DesktopTouchMismatch(stream, new[] { 1 }, null);
                }
            }
            Check(failure is null, failure ?? string.Empty);
            var upper = new RosenTouchStreamParser(validateBody: false);
            var slots = OniimaiFixtures.ReadTouch(upper, new byte[] { 40, 0xFF, 0xE1, 0x20, 0x3F, 0x80, 0x9F, 0xFF, 41 });
            Check(slots.Count == 1 && slots[0] == (31L | (1L << 5) | (31L << 15) | (31L << 25) | (31L << 30)),
                "Desktop framing reads only the five low bits of a body byte");
        }

        /// <summary>
        /// Garbage before a frame, frames split at every point, back-to-back frames, a missing end byte, a start byte
        /// inside a frame, resets and random noisy streams read in random chunks all frame exactly like the upstream
        /// desktop touch panel.
        /// </summary>
        [Test]
        public void RosenDesktopTouchStreamParity()
        {
            var a = DesktopTouchFrame(1L | (1L << 34));
            var b = DesktopTouchFrame(0x155555555L);
            var cases = new[]
            {
                Concat(new byte[] { 4, 7, 9, 41, 0xFF }, a),
                Concat(a, b, a),
                Concat(new byte[] { 40, 0, 0, 0, 40 }, a),
                Concat(a.AsSpan(0, 8).ToArray(), a),
                Concat(new byte[] { 40, 40, 1, 2, 3, 4, 5, 6, 41 }, b),
                Concat(new byte[] { 40, 1, 2, 3, 4, 5, 6, 7, 8, 41 }, a),
                Concat(new byte[] { 40, 1, 40, 3, 4, 5, 6, 7, 40, 0, 0, 0 }, new byte[] { 0, 0, 0, 0, 41 }, b),
            };
            string? failure = null;
            foreach (var stream in cases)
            {
                for (var split = 0; split <= stream.Length; split++)
                {
                    failure ??= DesktopTouchMismatch(stream, new[] { split, stream.Length }, null);
                }
            }
            var expected = new UpstreamRosenDesktop.TouchPanel();
            expected.Parse(Concat(a, b, a));
            Check(expected.Frames.Count == 3 && expected.Frames[1] == 0x155555555L, "Back-to-back golden frames");
            var random = new System.Random(35);
            for (var i = 0; i < 4000; i++)
            {
                var stream = NoisyTouchStream(random);
                var chunks = new[] { random.Next(1, 14), random.Next(1, 14), random.Next(1, 14), random.Next(1, 14) };
                failure ??= DesktopTouchMismatch(stream, chunks, i % 3 == 0 ? random.Next(0, 4) : null);
            }
            Check(failure is null, failure ?? string.Empty);
        }

        /// <summary>
        /// The validating parser still frames exactly like the Android parser before the codec was shared: the same
        /// committed sensors and the same pending state after every chunk, for every body byte value, resets and random
        /// noisy streams.
        /// </summary>
        [Test]
        public void RosenAndroidTouchStreamParity()
        {
            string? failure = null;
            var next = DesktopTouchFrame(1L << 33);
            for (var position = 1; position < RosenProtocol.TouchFrameLength; position++)
            {
                for (var value = 0; value < 256; value++)
                {
                    var frame = DesktopTouchFrame(0x2AAAAAAAAL);
                    frame[position] = (byte)value;
                    var stream = Concat(frame, next);
                    failure ??= AndroidTouchMismatch(stream, new[] { stream.Length }, null);
                    failure ??= AndroidTouchMismatch(stream, new[] { 1 }, null);
                }
            }
            var random = new System.Random(34);
            for (var i = 0; i < 4000; i++)
            {
                var stream = NoisyTouchStream(random);
                var chunks = new[] { random.Next(1, 14), random.Next(1, 14), random.Next(1, 14), random.Next(1, 14) };
                failure ??= AndroidTouchMismatch(stream, chunks, i % 3 == 0 ? random.Next(0, 4) : null);
            }
            Check(failure is null, failure ?? string.Empty);
        }

        /// <summary>
        /// The touch commands match the upstream desktop initialization for every panel side, sensor code and
        /// sensitivity level of every group, and the Android start and stop commands are their ASCII concatenations.
        /// </summary>
        [Test]
        public void RosenDesktopTouchCommandParity()
        {
            string? failure = null;
            var baseLevels = new short[] { 3, -2, 5, -4, 1 };
            foreach (var player in new[] { 1, 2, 0 })
            {
                var side = RosenProtocol.TouchPanelSide(player);
                Check(side == UpstreamRosenDesktop.TouchPanelSide(player), $"Touch panel side of player {player}");
                for (var sensor = 0; sensor < 256; sensor++)
                {
                    var code = (byte)sensor;
                    if (RosenProtocol.FormatTouchRatioCommand(side, code) != UpstreamRosenDesktop.RatioCommand(side, code))
                    {
                        failure ??= $"Ratio command {side} {sensor:X2}";
                    }
                    for (var group = 0; group < 5; group++)
                    {
                        for (var level = -7; level <= 7; level++)
                        {
                            var levels = (short[])baseLevels.Clone();
                            levels[group] = (short)level;
                            var tuple = (levels[0], levels[1], levels[2], levels[3], levels[4]);
                            var value = RosenProtocol.GetTouchSensitivityValue(code, tuple);
                            var expected = UpstreamRosenDesktop.GetSensitivityValue(code, tuple);
                            if (value != expected
                                || RosenProtocol.FormatTouchSensitivityCommand(side, code, value)
                                    != UpstreamRosenDesktop.SensitivityCommand(side, code, expected))
                            {
                                failure ??= $"Sensitivity {side} {sensor:X2} group {group} level {level}: {value:X2} != {expected:X2}";
                            }
                        }
                    }
                }
            }
            Check(failure is null, failure ?? string.Empty);
            Check(RosenProtocol.TouchResetCommand == "{RSET}" && RosenProtocol.TouchHaltCommand == "{HALT}"
                && RosenProtocol.TouchStatCommand == "{STAT}", "Touch control commands");
            Check(RosenProtocol.FormatTouchRatioCommand('L', 0x41) == "{LAr2}"
                && RosenProtocol.FormatTouchSensitivityCommand('R', 0x62, 0x0A) == "{Rbk\n}", "Golden ratio and sensitivity commands");
            Check(Encoding.ASCII.GetString(RosenProtocol.TouchStartCommand.ToArray()) == "{HALT}{RSET}{STAT}",
                "Android touch start command");
            Check(Encoding.ASCII.GetString(RosenProtocol.TouchStopCommand.ToArray()) == "{HALT}", "Android touch stop command");
        }

        /// <summary>
        /// The unescaped LED commands equal the upstream desktop packets for every value of every channel of every ring
        /// lamp, including the sync and escape values the desktop device has always written verbatim, and the commit.
        /// </summary>
        [Test]
        public void RosenDesktopLedPacketParity()
        {
            string? failure = null;
            var payload = new byte[RosenProtocol.LedColorPayloadLength];
            var packet = new byte[RosenProtocol.LedUnescapedColorCommandLength];
            var upstream = new byte[10];
            for (var index = 0; index < 8; index++)
            {
                for (var channel = 0; channel < 3; channel++)
                {
                    for (var value = 0; value < 256; value++)
                    {
                        var rgb = new[] { (byte)(value * 7), (byte)(value + 0x55), (byte)(0xFF - value) };
                        rgb[channel] = (byte)value;
                        RosenProtocol.EncodeLedColor(index, (rgb[0] << 16) | (rgb[1] << 8) | rgb[2], payload);
                        var length = RosenProtocol.EncodeLedCommand(RosenProtocol.LedNode, RosenProtocol.LedSetColorCommand,
                            payload, packet, escape: false);
                        UpstreamRosenDesktop.BuildScaledSetColorPacket(upstream, index, rgb[0], rgb[1], rgb[2]);
                        if (length != 10 || !OniimaiFixtures.Same(packet, upstream))
                        {
                            failure ??= $"LED {index} channel {channel} value {value:X2}: {OniimaiFixtures.Hex(packet)}";
                        }
                    }
                }
            }
            Check(failure is null, failure ?? string.Empty);
            Check(OniimaiFixtures.Same(RosenProtocol.EncodeLedCommand(17, 0x3C, ReadOnlySpan<byte>.Empty, escape: false),
                UpstreamRosenDesktop.UpdatePacket), "Desktop commit packet");
            Check(OniimaiFixtures.Hex(RosenProtocol.EncodeLedCommand(17, 0x31, new byte[] { 0, 0xE0, 0xD0, 0xDF }, escape: false))
                == "E01101053100E0D0DFD7", "Desktop writes sync and escape channel bytes verbatim");
            Check(OniimaiFixtures.Hex(RosenProtocol.EncodeLedCommand(17, 0x31, new byte[] { 7, 0xCF, 0xE0, 0xD0 }, escape: false))
                == "E01101053107CFE0D0CE", "Desktop unescaped golden with 0xCF");
            Check(Throws<ArgumentOutOfRangeException>(() => RosenProtocol.EncodeLedCommand(17, 0x31, new byte[4], new byte[9], false)),
                "An unescaped color command needs ten bytes");
        }

        /// <summary>
        /// One codec serves both framings: for every node, the five commands and random payloads, the escaped command
        /// the Android session sends unescapes to the unescaped command the desktop device sends, both carry the same
        /// header and additive checksum, and they differ only where a sync or escape byte occurs. The Android goldens
        /// hold too.
        /// </summary>
        [Test]
        public void RosenLedFramingParity()
        {
            string? failure = null;
            var random = new System.Random(15070);
            foreach (var command in new[] { 0x31, 0x39, 0x3C, 0x7D, 0xF0 })
            {
                for (var node = 1; node < 256; node++)
                {
                    var payload = new byte[random.Next(0, 9)];
                    random.NextBytes(payload);
                    var raw = RosenProtocol.EncodeLedCommand(node, command, payload, escape: false);
                    var escaped = RosenProtocol.EncodeLedCommand(node, command, payload);
                    var sum = 0;
                    for (var i = 1; i < raw.Length - 1; i++)
                    {
                        sum += raw[i];
                    }
                    var needsEscape = raw.AsSpan(1).IndexOfAny((byte)0xE0, (byte)0xD0) >= 0;
                    var valid = raw.Length == payload.Length + 6 && raw[0] == 0xE0 && raw[1] == node && raw[2] == 1
                        && raw[3] == payload.Length + 1 && raw[4] == command && raw[raw.Length - 1] == (byte)sum
                        && escaped[0] == 0xE0 && OniimaiFixtures.Same(OniimaiFixtures.Decode(escaped), raw.AsSpan(1))
                        && (needsEscape ? escaped.Length > raw.Length : OniimaiFixtures.Same(escaped, raw));
                    if (!valid)
                    {
                        failure ??= $"LED node {node} command {command:X2}: {OniimaiFixtures.Hex(raw)} / {OniimaiFixtures.Hex(escaped)}";
                    }
                }
            }
            Check(failure is null, failure ?? string.Empty);
            Check(OniimaiFixtures.Hex(RosenProtocol.EncodeLedCommand(17, 0x31, new byte[] { 0, 0xE0, 0xD0, 0xDF }))
                == "E01101053100D0DFD0CFDFD7", "Android escapes sync and escape channel bytes");
            Check(OniimaiFixtures.Hex(RosenProtocol.EncodeLedCommand(17, 0x31, new byte[] { 7, 0xCF, 0xE0, 0xD0 }))
                == "E01101053107CFD0DFD0CFCE", "Android escaped golden with 0xCF");
            Check(OniimaiFixtures.Hex(RosenProtocol.EncodeLedCommand(17, 0x39, new byte[] { 0xE0, 0xE0, 0xE0 }))
                == "E011010439D0DFD0DFD0DFEF", "Android cabinet FET golden");
            Check(OniimaiFixtures.Hex(RosenProtocol.EncodeLedCommand(17, 0x39, new byte[3])) == "E0110104390000004F",
                "Android cabinet off golden");
            Check(OniimaiFixtures.Hex(RosenProtocol.EncodeLedCommand(17, 0x3C, Array.Empty<byte>())) == "E01101013C4F",
                "Android commit equals the desktop commit");
            Check(OniimaiFixtures.Hex(RosenProtocol.EncodeLedCommand(17, 0xF0, Array.Empty<byte>())) == "E0110101F003",
                "Android board information golden");
            Check(OniimaiFixtures.Hex(RosenProtocol.EncodeLedCommand(17, 0x7D, Array.Empty<byte>())) == "E01101017D90",
                "Android enable replies golden");
            Check(RosenProtocol.ScaleColor(0xFFFFFF, 50) == 0x808080 && RosenProtocol.ScaleColor(0xE0D0CF, 100) == 0xE0D0CF,
                "Android brightness rounds to the nearest value");
        }

        /// <summary>Returns the mismatch between the shared IO4 slot decoder and the upstream desktop button ring.</summary>
        /// <param name="report">The input report.</param>
        /// <param name="player">The player index.</param>
        /// <returns>A failure message, or null when both decode the same slots.</returns>
        private static string? DesktopIo4Mismatch(byte[] report, int player)
        {
            var expected = new bool[RosenProtocol.ButtonSlotCount];
            var expectedDecoded = UpstreamRosenDesktop.DecodeButtons(report, player, expected);
            var actual = new bool[RosenProtocol.ButtonSlotCount];
            var decoded = RosenProtocol.TryDecodeIo4Slots(report, player, actual);
            if (decoded == expectedDecoded && actual.AsSpan().SequenceEqual(expected))
            {
                return null;
            }
            return $"IO4 P{player} report {OniimaiFixtures.Hex(report)}: decoded {decoded}, expected {expectedDecoded}";
        }

        /// <summary>Returns whether exactly one button slot is on.</summary>
        /// <param name="slots">The slots.</param>
        /// <param name="slot">The slot that must be on, or -1 when none may be.</param>
        /// <returns>True when only <paramref name="slot"/> is on.</returns>
        private static bool OnlySlot(bool[] slots, int slot)
        {
            for (var i = 0; i < slots.Length; i++)
            {
                if (slots[i] != (i == slot))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Builds a well-formed touch frame carrying 35 slots.</summary>
        /// <param name="slots">The slots, bits 0 to 34.</param>
        /// <returns>The frame: the start byte, seven body bytes and the end byte.</returns>
        private static byte[] DesktopTouchFrame(long slots)
        {
            var frame = new byte[9];
            frame[0] = 40;
            for (var i = 0; i < 7; i++)
            {
                frame[1 + i] = (byte)((slots >> (5 * i)) & 31);
            }
            frame[8] = 41;
            return frame;
        }

        /// <summary>Builds a random touch stream of delimiters, valid body bytes, other bytes and whole frames.</summary>
        /// <param name="random">The random source.</param>
        /// <returns>The stream.</returns>
        private static byte[] NoisyTouchStream(System.Random random)
        {
            var stream = new List<byte>();
            var length = random.Next(0, 120);
            while (stream.Count < length)
            {
                var pick = random.Next(100);
                if (pick < 20)
                {
                    stream.Add(40);
                }
                else if (pick < 32)
                {
                    stream.Add(41);
                }
                else if (pick < 75)
                {
                    stream.Add((byte)random.Next(0, 32));
                }
                else if (pick < 88)
                {
                    stream.Add((byte)random.Next(0, 256));
                }
                else
                {
                    stream.AddRange(DesktopTouchFrame(((long)random.Next() << 4) ^ random.Next()));
                }
            }
            return stream.ToArray();
        }

        /// <summary>
        /// Reads a stream in cycling chunk sizes with the desktop framing and the upstream desktop touch panel, and
        /// compares the committed frames and the pending state after every chunk.
        /// </summary>
        /// <param name="stream">The stream.</param>
        /// <param name="chunks">The chunk sizes, used in turn.</param>
        /// <param name="resetAfter">The chunk after which both parsers reset, or null.</param>
        /// <returns>A failure message, or null when both agree.</returns>
        private static string? DesktopTouchMismatch(byte[] stream, int[] chunks, int? resetAfter)
        {
            var upstream = new UpstreamRosenDesktop.TouchPanel();
            var parser = new RosenTouchStreamParser(validateBody: false);
            var frames = new List<long>();
            var offset = 0;
            for (var chunkIndex = 0; offset < stream.Length; chunkIndex++)
            {
                var size = Math.Min(chunks[chunkIndex % chunks.Length], stream.Length - offset);
                var chunk = new ReadOnlySpan<byte>(stream, offset, size);
                upstream.Parse(chunk);
                while (parser.TryRead(ref chunk, out var slots))
                {
                    frames.Add(slots);
                }
                offset += size;
                if (chunkIndex == resetAfter)
                {
                    upstream.Reset();
                    parser.Reset();
                }
                if (parser.InFrame != upstream.InFrame || frames.Count != upstream.Frames.Count)
                {
                    return $"Desktop touch stream {OniimaiFixtures.Hex(stream)} diverged after chunk {chunkIndex}";
                }
            }
            for (var i = 0; i < frames.Count; i++)
            {
                if (frames[i] != upstream.Frames[i])
                {
                    return $"Desktop touch stream {OniimaiFixtures.Hex(stream)} frame {i}: {frames[i]:X9} != {upstream.Frames[i]:X9}";
                }
            }
            return null;
        }

        /// <summary>
        /// Reads a stream in cycling chunk sizes with the validating parser and the Android parser before the codec was
        /// shared, and compares the committed sensors and the pending state after every chunk.
        /// </summary>
        /// <param name="stream">The stream.</param>
        /// <param name="chunks">The chunk sizes, used in turn.</param>
        /// <param name="resetAfter">The chunk after which both parsers reset, or null.</param>
        /// <returns>A failure message, or null when both agree.</returns>
        private static string? AndroidTouchMismatch(byte[] stream, int[] chunks, int? resetAfter)
        {
            var previous = new PreviousAndroidTouchParser();
            var parser = new RosenTouchStreamParser();
            var expected = new List<long>();
            var actual = new List<long>();
            var offset = 0;
            for (var chunkIndex = 0; offset < stream.Length; chunkIndex++)
            {
                var size = Math.Min(chunks[chunkIndex % chunks.Length], stream.Length - offset);
                var oldChunk = new ReadOnlySpan<byte>(stream, offset, size);
                while (previous.TryRead(ref oldChunk, out var sensors))
                {
                    expected.Add(sensors);
                }
                var chunk = new ReadOnlySpan<byte>(stream, offset, size);
                while (parser.TryRead(ref chunk, out var slots))
                {
                    actual.Add(slots & RosenProtocol.TouchSensorMask);
                }
                offset += size;
                if (chunkIndex == resetAfter)
                {
                    previous.Reset();
                    parser.Reset();
                }
                if (parser.InFrame != previous.InFrame || actual.Count != expected.Count)
                {
                    return $"Android touch stream {OniimaiFixtures.Hex(stream)} diverged after chunk {chunkIndex}";
                }
            }
            for (var i = 0; i < actual.Count; i++)
            {
                if (actual[i] != expected[i])
                {
                    return $"Android touch stream {OniimaiFixtures.Hex(stream)} frame {i}: {actual[i]:X9} != {expected[i]:X9}";
                }
            }
            return null;
        }

        /// <summary>Concatenates byte arrays.</summary>
        /// <param name="parts">The arrays.</param>
        /// <returns>The concatenation.</returns>
        private static byte[] Concat(params byte[][] parts)
        {
            var result = new List<byte>();
            foreach (var part in parts)
            {
                result.AddRange(part);
            }
            return result.ToArray();
        }

#if UNITY_STANDALONE
        /// <summary>
        /// The refactored desktop button ring publishes exactly what the upstream device published for a random
        /// sequence of IO4 reports of every length around the minimum, for both players and across disconnects: the
        /// same live states and the same edges at every frame.
        /// </summary>
        [Test]
        public void RosenDesktopButtonRingDeviceParity()
        {
            using var settings = new SettingsScope();
            var previousPlayer = DeviceTestSupport.SetPlayerIndex(1);
            try
            {
                string? failure = null;
                var random = new System.Random(12);
                foreach (var player in new[] { 1, 2 })
                {
                    DeviceTestSupport.SetPlayerIndex(player);
                    var device = new RosenButtonRingDevice();
                    var parse = DeviceTestSupport.BindParser(device);
                    var upstream = new InputStateBuffer(12);
                    for (var i = 0; i < 3000; i++)
                    {
                        var report = new byte[random.Next(28, 40)];
                        random.NextBytes(report);
                        parse(report);
                        UpstreamRosenDesktop.ParseButtons(report, player, upstream);
                        if (i % 500 == 499)
                        {
                            PrivateMember.Invoke(device, "OnDisconnected");
                            upstream.Clear();
                        }
                        if (i % 3 == 0)
                        {
                            device.OnPreUpdate();
                            upstream.OnPreUpdate();
                            var actual = ReadSnapshot(12, (states, on, off) => device.ReadButtons(states, on, off));
                            var expected = ReadSnapshot(12, (states, on, off) => upstream.CopyTo(states, on, off));
                            if (actual != expected)
                            {
                                failure ??= $"Button ring P{player} report {i} {OniimaiFixtures.Hex(report)}: {actual} != {expected}";
                            }
                        }
                    }
                }
                Check(failure is null, failure ?? string.Empty);
            }
            finally
            {
                DeviceTestSupport.SetPlayerIndex(previousPlayer);
            }
        }

        /// <summary>
        /// The refactored desktop touch panel publishes exactly what the upstream device published for random noisy
        /// streams read in random chunks and across disconnects: the same live states and the same edges of all 35
        /// slots at every frame.
        /// </summary>
        [Test]
        public void RosenDesktopTouchPanelDeviceParity()
        {
            using var settings = new SettingsScope();
            string? failure = null;
            var random = new System.Random(36);
            var device = new RosenTouchPanelDevice();
            var parse = DeviceTestSupport.BindParser(device);
            var upstream = new UpstreamRosenDesktop.TouchPanel();
            for (var i = 0; i < 1500; i++)
            {
                var stream = NoisyTouchStream(random);
                var offset = 0;
                while (offset < stream.Length)
                {
                    var size = Math.Min(random.Next(1, 14), stream.Length - offset);
                    parse(stream.AsSpan(offset, size));
                    upstream.Parse(stream.AsSpan(offset, size));
                    offset += size;
                }
                if (i % 250 == 249)
                {
                    PrivateMember.Invoke(device, "OnDisconnected");
                    upstream.Reset();
                    upstream.States.Clear();
                }
                device.OnPreUpdate();
                upstream.States.OnPreUpdate();
                var actual = ReadSnapshot(35, (states, on, off) => device.ReadTouchPanel(states, on, off));
                var expected = ReadSnapshot(35, (states, on, off) => upstream.States.CopyTo(states, on, off));
                if (actual != expected)
                {
                    failure ??= $"Touch stream {i} {OniimaiFixtures.Hex(stream)}: {actual} != {expected}";
                }
            }
            Check(failure is null, failure ?? string.Empty);
        }

        /// <summary>
        /// The refactored desktop LED device encodes the same commit packet and the same color packet as the upstream
        /// device for every channel value at several brightness factors, including colors above one.
        /// </summary>
        [Test]
        public void RosenDesktopLedDevicePacketParity()
        {
            var update = PrivateMember.GetStaticField<byte[]>(typeof(RosenLedDevice), "UpdatePacket");
            Check(OniimaiFixtures.Same(update, UpstreamRosenDesktop.UpdatePacket), "Desktop LED commit packet");
            string? failure = null;
            var actual = new byte[10];
            var expected = new byte[10];
            foreach (var brightness in new[] { 0f, 0.25f, 1f / 3f, 0.5f, 0.7f, 1f })
            {
                for (var k = 0; k < 256; k++)
                {
                    foreach (var color in new[]
                    {
                        new Color(k / 255f, (255 - k) / 255f, ((k * 13) & 255) / 255f),
                        new Color(k / 100f, 1f + (k / 512f), 0.5f),
                    })
                    {
                        RosenLedDevice.BuildSetColorPacket(actual, k % 8, color, brightness);
                        UpstreamRosenDesktop.BuildSetColorPacket(expected, k % 8, color, brightness);
                        if (!OniimaiFixtures.Same(actual, expected))
                        {
                            failure ??= $"LED color {color} at {brightness}: {OniimaiFixtures.Hex(actual)} != {OniimaiFixtures.Hex(expected)}";
                        }
                    }
                }
            }
            Check(failure is null, failure ?? string.Empty);
        }

        /// <summary>Reads one state snapshot and formats it for comparison.</summary>
        /// <param name="count">The number of slots.</param>
        /// <param name="read">Reads the live states and the edges since the previous frame.</param>
        /// <returns>The snapshot as text: one character per slot for states, presses and releases.</returns>
        private static string ReadSnapshot(int count, Action<bool[], bool[], bool[]> read)
        {
            var states = new bool[count];
            var on = new bool[count];
            var off = new bool[count];
            read(states, on, off);
            var builder = new StringBuilder(count * 3 + 2);
            foreach (var array in new[] { states, on, off })
            {
                foreach (var value in array)
                {
                    builder.Append(value ? '1' : '0');
                }
                builder.Append('/');
            }
            return builder.ToString();
        }
#endif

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
            Check(registry.Profiles.Count == 2 && registry.Profiles[0].Id == RosenAndroidUsbProfile.ProfileId
                && registry.Profiles[1].Id == DaoAndroidUsbProfile.ProfileId, "vendor registrations are discovered in priority order");
            Check(registry.FindProfile(RosenAndroidUsbProfile.ProfileId) is not null && registry.FindProfile("maipico") is null,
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
            var attribute = new AndroidUsbProfileAttribute(typeof(RosenAndroidUsbProfileFactory), 7);
            Check(attribute.FactoryType == typeof(RosenAndroidUsbProfileFactory) && attribute.Priority == 7,
                "the registration attribute keeps its factory and priority");
            Check(new RosenAndroidUsbProfileFactory().Create().Id == RosenAndroidUsbProfile.ProfileId
                && new DaoAndroidUsbProfileFactory().Create().Id == DaoAndroidUsbProfile.ProfileId,
                "the factories construct their profiles directly");
        }

        /// <summary>The recorded onii-mai composite device matches with IF0 IO4, the named CDC roles, and IF1 unclaimed.</summary>
        [Test]
        public void AndroidUsbOniimaiRecognition()
        {
            var registry = AndroidUsbProfileRegistry.Shared;
            var match = registry.Match(UsbFixtures.Oniimai("/dev/bus/usb/001/004", true, true));
            var binding = match.Binding as RosenAndroidUsbBinding;
            Check(match.Kind == AndroidUsbMatchKind.Match && binding is not null && binding.ProfileId == RosenAndroidUsbProfile.ProfileId,
                "onii-mai matches");
            Check(binding!.Io4!.Id == 0, "IF0 is the IO4 button board");
            Check(binding.Keyboard is null, "IF1 keyboard stays unclaimed in IO4 mode");
            Check(binding.Touch.Id == 3 && binding.TouchData.Id == 4, "named touch CDC control interface");
            Check(binding.Led!.Id == 5 && binding.LedData!.Id == 6, "named LED CDC control interface");

            var keyboardMode = UsbFixtures.OniimaiInterfaces(true);
            keyboardMode.RemoveAt(0);
            match = registry.Match(UsbFixtures.Device("/dev/k", 3235, 34, "Rosen", "onii-mai controller", true, keyboardMode));
            binding = match.Binding as RosenAndroidUsbBinding;
            Check(match.Kind == AndroidUsbMatchKind.Match && binding!.Keyboard is not null && binding.Io4 is null,
                "keyboard button mode without IO4");

            var noUnion = UsbFixtures.OniimaiInterfaces(true);
            noUnion[3] = UsbFixtures.Cdc(3, "onii-mai Touch", -1);
            Check(registry.Match(UsbFixtures.Device("/dev/u", 3235, 33, "Rosen", "onii-mai controller", true, noUnion)).Kind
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
            Check(registry.Match(UsbFixtures.Device("/dev/p", 3235, 33, "Rosen", "onii-mai controller", true, noTouchName)).Kind
                == AndroidUsbMatchKind.Unsupported, "after the permission a missing touch interface is rejected");
        }

        /// <summary>Unrelated IO4 boards, wrong layouts, broken CDC pairs and duplicates.</summary>
        [Test]
        public void AndroidUsbOniimaiRejections()
        {
            var registry = AndroidUsbProfileRegistry.Shared;
            var noKeyboard = UsbFixtures.OniimaiInterfaces(true);
            noKeyboard[1] = UsbFixtures.Hid(1, "Other HID", null, UsbFixtures.In(3));
            Check(registry.Match(UsbFixtures.Device("/dev/p", 3235, 33, "Rosen", "onii-mai controller", true, noKeyboard)).Kind
                == AndroidUsbMatchKind.Unsupported, "after the permission IF1 must be the controller keyboard");
            var noIo4 = UsbFixtures.OniimaiInterfaces(true);
            noIo4[0] = UsbFixtures.Hid(0, "onii-mai NFC 2", null, UsbFixtures.In(3));
            Check(registry.Match(UsbFixtures.Device("/dev/p", 3235, 33, "Rosen", "onii-mai controller", true, noIo4)).Kind
                == AndroidUsbMatchKind.Unsupported, "after the permission IF0 must be the IO4 board");
            Check(registry.Match(UsbFixtures.Device("/dev/p", 3235, 33, "Rosen", "onii-mai controller", false, noIo4)).Kind
                == AndroidUsbMatchKind.AwaitingPermission, "an unverifiable layout before the permission still awaits it");

            var io4Only = UsbFixtures.Device("/dev/io4", 0x0CA3, 0x0021, "Arcade", "I/O CONTROL BD", true,
                new List<AndroidUsbInterfaceDescriptor> { UsbFixtures.Hid(0, "I/O CONTROL BD;15257;01;90;1831;6679A;00;", null, UsbFixtures.In(3)) });
            Check(registry.IsCandidate(io4Only), "the shared IO4 pair is inspected");
            Check(registry.Match(io4Only).Kind == AndroidUsbMatchKind.Unsupported, "an unrelated IO4 board is unsupported");
            var unsupported = registry.Select(new[] { io4Only }, 0, 0);
            Check(unsupported.Action == AndroidUsbSelectionAction.Unsupported
                && unsupported.Status == AndroidUsbSelectionStatus.UnsupportedDevice, "an inspected but unsupported device is reported");
            var otherIo4 = UsbFixtures.Device("/dev/io4c", 0x0CA3, 0x0022, "Arcade", "I/O CONTROL BD", true,
                new List<AndroidUsbInterfaceDescriptor>(io4Only.Interfaces));
            Check(!registry.IsCandidate(otherIo4) && registry.Match(otherIo4).Kind == AndroidUsbMatchKind.Unsupported,
                "another IO4 product ID is never opened");
            var io4SamePair = UsbFixtures.Device("/dev/io4b", 3235, 33, "Arcade", "I/O CONTROL BD", true,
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
            Check(registry.Match(UsbFixtures.Device("/dev/b", 3235, 33, "Rosen", "onii-mai controller", true, broken)).Kind
                == AndroidUsbMatchKind.Unsupported, "a touch CDC without a class-10 data interface is rejected");
            var noBulkOut = UsbFixtures.OniimaiInterfaces(true);
            noBulkOut[6] = new AndroidUsbInterfaceDescriptor(6, 0, 10, 0, 0, null, -1, null, new[] { UsbFixtures.In(2) });
            Check(registry.Match(UsbFixtures.Device("/dev/b", 3235, 33, "Rosen", "onii-mai controller", true, noBulkOut)).Kind
                == AndroidUsbMatchKind.Unsupported, "an LED CDC data interface needs bulk IN and OUT");
            var io4NoIn = UsbFixtures.OniimaiInterfaces(true);
            io4NoIn[0] = UsbFixtures.Hid(0, "I/O CONTROL BD;15257;01;", null, UsbFixtures.Out(3));
            Check(registry.Match(UsbFixtures.Device("/dev/b", 3235, 33, "Rosen", "onii-mai controller", true, io4NoIn)).Kind
                == AndroidUsbMatchKind.Unsupported, "an IO4 board needs an interrupt IN endpoint");

            var duplicate = UsbFixtures.OniimaiInterfaces(true);
            duplicate.Add(UsbFixtures.Cdc(9, "onii-mai Touch", 10));
            duplicate.Add(UsbFixtures.Data(10));
            var ambiguous = UsbFixtures.Device("/dev/d", 3235, 33, "Rosen", "onii-mai controller", true, duplicate);
            Check(registry.Match(ambiguous).Kind == AndroidUsbMatchKind.Ambiguous, "duplicate touch interfaces are ambiguous");
            var ambiguity = registry.Select(new[] { ambiguous }, 0, 0);
            Check(ambiguity.Action == AndroidUsbSelectionAction.Ambiguous && ambiguity.Status == AndroidUsbSelectionStatus.AmbiguousDevice,
                "ambiguity is reported");
        }

        /// <summary>Role detection keeps the former name rules.</summary>
        [Test]
        public void AndroidUsbOniimaiRoles()
        {
            Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Hid(0, "  ONII-MAI io4 HID ", null)) == RosenAndroidUsbProfile.Role.Io4,
                "named IO4 HID");
            Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Hid(0, "oniimai io4", null)) == RosenAndroidUsbProfile.Role.Io4,
                "alternate spelling");
            Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Cdc(1, "onii-mai command", 2)) == RosenAndroidUsbProfile.Role.None,
                "command channel unused");
            Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Hid(2, "onii-mai NFC", null)) == RosenAndroidUsbProfile.Role.None,
                "NFC interface unused");
            Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Hid(0, "other io4", null)) == RosenAndroidUsbProfile.Role.Io4,
                "IO4 names of other Rosen controllers");
            Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Cdc(1, "CDC-ACM IF1", 2)) == RosenAndroidUsbProfile.Role.None,
                "generic CDC names");
            var alternate = new AndroidUsbInterfaceDescriptor(3, 1, 2, 2, 0, "onii-mai Touch", 4, null,
                Array.Empty<AndroidUsbEndpointDescriptor>());
            Check(RosenAndroidUsbProfile.RoleOf(alternate) == RosenAndroidUsbProfile.Role.None, "alternate settings are ignored");
            Check(!RosenAndroidUsbProfile.IsNamed("onii-mai") && RosenAndroidUsbProfile.IsNamed(" Onii-Mai Touch ")
                && !RosenAndroidUsbProfile.IsNamed(null), "onii-mai names need the prefix and a word after it");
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
            var io4Only = UsbFixtures.Device("/dev/io4", 3235, 33, "Arcade", "I/O CONTROL BD", true,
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
                + "{\"profile\":\"rosen\",\"vendorId\":3235,\"productId\":33,\"names\":[]},"
                + "{\"profile\":\"rosen\",\"vendorId\":-1,\"productId\":-1,\"names\":[\"onii-mai \",\"oniimai \"]},"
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
            var binding = (RosenAndroidUsbBinding)AndroidUsbProfileRegistry.Shared.Match(
                UsbFixtures.Oniimai("/dev/a", true, true, 5)).Binding!;
            var plan = binding.CreateOpenPlan();
            Check(plan.ProfileId == "rosen" && plan.Attachment == 5 && plan.Channels.Count == 3 && plan.KeyboardInterface == -1
                && plan.KeyRoutes.Count == 0, "the IO4-mode plan has three channels and no key route");
            var touch = plan.FindChannel(RosenAndroidUsbBinding.TouchSlot)!;
            Check(touch.Kind == AndroidUsbTransferKind.CdcAcm && touch.InterfaceId == 3 && touch.DataInterfaceId == 4
                && touch.InEndpoint == 0x81 && touch.OutEndpoint == 0x01 && touch.BaudRate == 9600 && touch.DataBits == 8
                && touch.StopBits == 1 && touch.Parity == 0 && touch.Dtr && touch.Rts && touch.IsRequiredInput
                && touch.OutputPolicy == AndroidUsbOutputPolicy.None, "touch CDC at 9600 8N1 with DTR and RTS");
            Check(Encoding.ASCII.GetString(touch.StartupBytes) == "{HALT}{RSET}{STAT}"
                && Encoding.ASCII.GetString(touch.ClosingBytes) == "{HALT}", "touch startup and closing bytes");
            var io4 = plan.FindChannel(RosenAndroidUsbBinding.Io4Slot)!;
            Check(io4.Kind == AndroidUsbTransferKind.Hid && io4.InterfaceId == 0 && io4.InEndpoint == 0x81 && io4.OutEndpoint == 0x01
                && io4.HidNumbered && io4.HidInputReportLength == 64 && io4.HidOutputReportId == 0x10
                && io4.HidOutputReportLength == 64 && io4.IsRequiredInput && io4.OutputPolicy == AndroidUsbOutputPolicy.LatestFrame
                && io4.OutputRetryFirstMs == 2000 && io4.OutputRetryMaxMs == 2000, "IO4 HID IN 64 and ceiling OUT 64 with 2 s retry");
            Check(io4.CloseSteps.Count == 1 && io4.CloseSteps[0].Payload.Length == 64 && io4.CloseSteps[0].Payload[0] == 0x10
                && io4.CloseSteps[0].Payload[1] == 0x41 && io4.CloseSteps[0].Payload[4] == 0 && io4.CloseSteps[0].ExpectedReply is null
                && io4.PauseSteps.Count == 1, "the ceiling blackout report is prearmed");
            var led = plan.FindChannel(RosenAndroidUsbBinding.LedSlot)!;
            Check(led.Kind == AndroidUsbTransferKind.CdcAcm && led.InterfaceId == 5 && led.DataInterfaceId == 6 && led.BaudRate == 115200
                && !led.IsRequiredInput && led.OutputPolicy == AndroidUsbOutputPolicy.Acknowledged, "LED CDC at 115200 is optional output");
            var expected = RosenProtocol.CreateTerminalBlackout(17, 0, true);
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
            Check(AndroidUsbJson.Integer(root, "version") == 1 && AndroidUsbJson.String(root, "profile") == "rosen"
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
            var keyboard = (RosenAndroidUsbBinding)AndroidUsbProfileRegistry.Shared.Match(
                UsbFixtures.Device("/dev/k", 3235, 34, "Rosen", "onii-mai controller", true, keyboardMode)).Binding!;
            var keyPlan = keyboard.CreateOpenPlan();
            Check(keyPlan.FindChannel(RosenAndroidUsbBinding.Io4Slot) is null && keyPlan.KeyboardInterface == 1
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
            var rig = new DriverRig(new RosenAndroidUsbDriver(true, false));
            rig.OpenChannels((RosenAndroidUsbBinding.TouchSlot, 1), (RosenAndroidUsbBinding.Io4Slot, 2));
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
                .Add(AndroidUsbRecordKind.StreamData, 0, 1, 13, 19, DesktopTouchFrame((1L << 17) | (1L << 34))));
            Check(rig.Input.TouchClicks[16] == 2, "C1 -> released -> C2 is two center clicks");
            Check(!rig.Input.TouchStates[AndroidControllerFrame.TransportSlotCount - 1],
                "the fifth bit of the last body byte never presses the unused 35th touch slot");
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

            var keyboard = new DriverRig(new RosenAndroidUsbDriver(false, true));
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
            var driver = (RosenAndroidUsbDriver)rig.Driver;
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
            var none = new DriverRig(new RosenAndroidUsbDriver(false, true));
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
        internal static List<long> ReadTouch(RosenTouchStreamParser parser, ReadOnlySpan<byte> chunk)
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
    internal sealed class FakeLedTransport : IRosenLedTransport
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

    /// <summary>Runs an <see cref="RosenLedSession"/> on a simulated millisecond clock with an optional frame producer.</summary>
    internal sealed class LedRig
    {
        /// <summary>The next producer submission time.</summary>
        private long _nextSubmit;
        /// <summary>The replies held back by <see cref="ReplyDelayMs"/>, with their delivery time.</summary>
        private readonly Queue<(long DueAt, long Handle, byte[] Bytes)> _delayed = new();

        /// <summary>Creates a rig at time zero.</summary>
        internal LedRig()
        {
            Session = new RosenLedSession(Transport);
        }

        /// <summary>Gets the fake board.</summary>
        internal FakeLedTransport Transport { get; } = new();
        /// <summary>Gets the session.</summary>
        internal RosenLedSession Session { get; }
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
    internal sealed class FakeCeilingTransport : IRosenCeilingTransport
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

    /// <summary>Runs an <see cref="RosenCeilingOutput"/> on a simulated millisecond clock with an optional frame producer.</summary>
    internal sealed class CeilingRig
    {
        /// <summary>The next producer submission time.</summary>
        private long _nextSubmit;

        /// <summary>Gets the fake IO4 handle.</summary>
        internal FakeCeilingTransport Transport { get; } = new();
        /// <summary>Gets the ceiling output.</summary>
        internal RosenCeilingOutput Output { get; } = new();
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

        /// <summary>The recorded onii-mai controller layout: "onii-mai controller", IO4-mode 3235:33.</summary>
        /// <param name="path">The device path.</param>
        /// <param name="permitted">Whether the permission is granted; the device strings are known only then.</param>
        /// <param name="names">Whether the interface strings are known.</param>
        /// <param name="attachment">The attachment token.</param>
        /// <param name="denied">Whether the permission was denied during this attachment.</param>
        /// <returns>The device.</returns>
        internal static AndroidUsbDeviceDescriptor Oniimai(string path, bool permitted, bool names, long attachment = 1,
                                                           bool denied = false)
        {
            return new AndroidUsbDeviceDescriptor(attachment, path, 3235, 33, permitted ? "Rosen" : null,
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
            var rig = new DriverRig(new RosenAndroidUsbDriver(true, false));
            rig.OpenChannels((RosenAndroidUsbBinding.TouchSlot, 1), (RosenAndroidUsbBinding.Io4Slot, 2));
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
            Apply(Open(), w => w.Add(AndroidUsbRecordKind.StreamData, RosenAndroidUsbBinding.TouchSlot, handle, _sequence++,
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

    /// <summary>
    /// Verbatim copies of the desktop Rosen wire logic at upstream origin/dev 6d25b0b2f, before it moved into
    /// <see cref="RosenProtocol"/>: <c>RosenButtonRingDevice.Parse</c>, <c>RosenTouchPanelDevice.Parse</c>, its
    /// initialization commands and <c>GetSensitivityValue</c>, and <c>RosenLedDevice</c>'s packets and update loop. Only
    /// the static configuration reads became parameters and the serial writes are recorded; the desktop parity tests
    /// compare the shared codec and the refactored devices to these copies byte for byte.
    /// </summary>
    internal static class UpstreamRosenDesktop
    {
        const int IO4_BA1_OFFSET = 0b00000100;
        const int IO4_BA2_OFFSET = 0b00001000;
        const int IO4_BA3_OFFSET = 0b00000001;
        const int IO4_BA4_OFFSET = 0b10000000;
        const int IO4_BA5_OFFSET = 0b01000000;
        const int IO4_BA6_OFFSET = 0b00100000;
        const int IO4_BA7_OFFSET = 0b00010000;
        const int IO4_BA8_OFFSET = 0b00001000;
        const int IO4_TEST_OFFSET = 0b00000010;
        const int IO4_SELECT_P1_OFFSET = 0b00000010;
        const int IO4_SERVICE_OFFSET = 0b00000001;
        const int IO4_SELECT_P2_OFFSET = 0b01000000;

        const int IO4_BA1_1P_INDEX = 28;
        const int IO4_BA2_1P_INDEX = 28;
        const int IO4_BA3_1P_INDEX = 28;
        const int IO4_BA4_1P_INDEX = 29;
        const int IO4_BA5_1P_INDEX = 29;
        const int IO4_BA6_1P_INDEX = 29;
        const int IO4_BA7_1P_INDEX = 29;
        const int IO4_BA8_1P_INDEX = 29;

        const int IO4_BA1_2P_INDEX = 30;
        const int IO4_BA2_2P_INDEX = 30;
        const int IO4_BA3_2P_INDEX = 30;
        const int IO4_BA4_2P_INDEX = 31;
        const int IO4_BA5_2P_INDEX = 31;
        const int IO4_BA6_2P_INDEX = 31;
        const int IO4_BA7_2P_INDEX = 31;
        const int IO4_BA8_2P_INDEX = 31;

        const int IO4_TEST_INDEX = 29;
        const int IO4_SELECT_P1_INDEX = 28;
        const int IO4_SERVICE_INDEX = 25;
        const int IO4_SELECT_P2_INDEX = 28;

        /// <summary>The upstream commit packet.</summary>
        internal static readonly byte[] UpdatePacket = { 0xE0, 0x11, 0x01, 0x01, 0x3C, 0x4F };

        /// <summary>
        /// The upstream <c>RosenButtonRingDevice.Parse</c> up to the keyboard overlay: decodes the twelve button slots.
        /// </summary>
        /// <param name="reportData">The input report, including the report ID.</param>
        /// <param name="playerIndex">The player index the upstream device read from <c>IODetector.PlayerIndex</c>.</param>
        /// <param name="buffer">Receives the twelve button slots.</param>
        /// <returns>False when the upstream device ignored the report without publishing.</returns>
        internal static bool DecodeButtons(ReadOnlySpan<byte> reportData, int playerIndex, Span<bool> buffer)
        {
            if (reportData.Length < (playerIndex == 2 ? 33 : 31))
            {
                return false;
            }
            buffer.Clear();
            reportData = reportData.Slice(1); // skip report id
            switch (playerIndex)
            {
                case 1:
                    buffer[0] = (~reportData[IO4_BA1_1P_INDEX] & IO4_BA1_OFFSET) != 0;
                    buffer[1] = (~reportData[IO4_BA2_1P_INDEX] & IO4_BA2_OFFSET) != 0;
                    buffer[2] = (~reportData[IO4_BA3_1P_INDEX] & IO4_BA3_OFFSET) != 0;
                    buffer[3] = (~reportData[IO4_BA4_1P_INDEX] & IO4_BA4_OFFSET) != 0;
                    buffer[4] = (~reportData[IO4_BA5_1P_INDEX] & IO4_BA5_OFFSET) != 0;
                    buffer[5] = (~reportData[IO4_BA6_1P_INDEX] & IO4_BA6_OFFSET) != 0;
                    buffer[6] = (~reportData[IO4_BA7_1P_INDEX] & IO4_BA7_OFFSET) != 0;
                    buffer[7] = (~reportData[IO4_BA8_1P_INDEX] & IO4_BA8_OFFSET) != 0;
                    break;
                case 2:
                    buffer[0] = (~reportData[IO4_BA1_2P_INDEX] & IO4_BA1_OFFSET) != 0;
                    buffer[1] = (~reportData[IO4_BA2_2P_INDEX] & IO4_BA2_OFFSET) != 0;
                    buffer[2] = (~reportData[IO4_BA3_2P_INDEX] & IO4_BA3_OFFSET) != 0;
                    buffer[3] = (~reportData[IO4_BA4_2P_INDEX] & IO4_BA4_OFFSET) != 0;
                    buffer[4] = (~reportData[IO4_BA5_2P_INDEX] & IO4_BA5_OFFSET) != 0;
                    buffer[5] = (~reportData[IO4_BA6_2P_INDEX] & IO4_BA6_OFFSET) != 0;
                    buffer[6] = (~reportData[IO4_BA7_2P_INDEX] & IO4_BA7_OFFSET) != 0;
                    buffer[7] = (~reportData[IO4_BA8_2P_INDEX] & IO4_BA8_OFFSET) != 0;
                    break;
            }
            buffer[8] = (reportData[IO4_TEST_INDEX] & IO4_TEST_OFFSET) != 0;
            buffer[9] = (reportData[IO4_SELECT_P1_INDEX] & IO4_SELECT_P1_OFFSET) != 0;
            buffer[10] = (reportData[IO4_SERVICE_INDEX] & IO4_SERVICE_OFFSET) != 0;
            buffer[11] = (reportData[IO4_SELECT_P2_INDEX] & IO4_SELECT_P2_OFFSET) != 0;
            return true;
        }

        /// <summary>The upstream <c>RosenButtonRingDevice.Parse</c>, publishing into a state buffer.</summary>
        /// <param name="reportData">The input report, including the report ID.</param>
        /// <param name="playerIndex">The player index.</param>
        /// <param name="buttons">The twelve-slot state buffer the upstream device published to.</param>
        internal static void ParseButtons(ReadOnlySpan<byte> reportData, int playerIndex, InputStateBuffer buttons)
        {
            Span<bool> buffer = stackalloc bool[12];
            if (!DecodeButtons(reportData, playerIndex, buffer))
            {
                return;
            }
            KeyboardHelper.ReadFunctionButtons(buffer);
            buttons.Publish(buffer);
        }

        /// <summary>The upstream panel side of the touch commands.</summary>
        /// <param name="playerIndex">The player index.</param>
        /// <returns>The side character.</returns>
        internal static char TouchPanelSide(int playerIndex)
        {
            return playerIndex == 1 ? 'L' : 'R';
        }

        /// <summary>The upstream ratio command.</summary>
        /// <param name="index">The panel side.</param>
        /// <param name="a">The sensor code.</param>
        /// <returns>The command text.</returns>
        internal static string RatioCommand(char index, byte a)
        {
            return $"{{{index}{(char)a}r2}}";
        }

        /// <summary>The upstream sensitivity command.</summary>
        /// <param name="index">The panel side.</param>
        /// <param name="a">The sensor code.</param>
        /// <param name="value">The sensitivity value.</param>
        /// <returns>The command text.</returns>
        internal static string SensitivityCommand(char index, byte a, byte value)
        {
            return $"{{{index}{(char)a}k{(char)value}}}";
        }

        /// <summary>The commands the upstream <c>InitTouchPanel</c> wrote, in order.</summary>
        /// <param name="playerIndex">The player index.</param>
        /// <param name="sens">The configured sensitivities.</param>
        /// <returns>The written command texts.</returns>
        internal static List<string> InitTouchPanelCommands(int playerIndex, (short A, short B, short C, short D, short E) sens)
        {
            var writes = new List<string>();
            var index = playerIndex == 1 ? 'L' : 'R';
            writes.Add("{RSET}");
            writes.Add("{HALT}");
            for (byte a = 0x41; a <= 0x62; a++)
            {
                var cmd = $"{{{index}{(char)a}r2}}";
                writes.Add(cmd);
            }
            for (byte a = 0x41; a <= 0x62; a++)
            {
                var value = GetSensitivityValue(a, sens);
                var cmd = $"{{{index}{(char)a}k{(char)value}}}";
                writes.Add(cmd);
            }
            writes.Add("{STAT}");
            return writes;
        }

        /// <summary>The upstream <c>RosenTouchPanelDevice.GetSensitivityValue</c>.</summary>
        /// <param name="sensor">The sensor code.</param>
        /// <param name="sens">The configured sensitivities.</param>
        /// <returns>The sensitivity value.</returns>
        internal static byte GetSensitivityValue(byte sensor, (short A, short B, short C, short D, short E) sens)
        {
            const int A1 = 0x41;
            const int A2 = 0x42;
            const int A3 = 0x43;
            const int A4 = 0x44;
            const int A5 = 0x45;
            const int A6 = 0x46;
            const int A7 = 0x47;
            const int A8 = 0x48;

            const int B1 = 0x49;
            const int B2 = 0x4A;
            const int B3 = 0x4B;
            const int B4 = 0x4C;
            const int B5 = 0x4D;
            const int B6 = 0x4E;
            const int B7 = 0x4F;
            const int B8 = 0x50;

            const int C1 = 0x51;
            const int C2 = 0x52;

            const int D1 = 0x53;
            const int D2 = 0x54;
            const int D3 = 0x55;
            const int D4 = 0x56;
            const int D5 = 0x57;
            const int D6 = 0x58;
            const int D7 = 0x59;
            const int D8 = 0x5A;

            const int E1 = 0x5B;
            const int E2 = 0x5C;
            const int E3 = 0x5D;
            const int E4 = 0x5E;
            const int E5 = 0x5F;
            const int E6 = 0x60;
            const int E7 = 0x61;
            const int E8 = 0x62;

            var (A, B, C, D, E) = sens;
            var s = 0;

            switch (sensor)
            {
                case A1:
                case A2:
                case A3:
                case A4:
                case A5:
                case A6:
                case A7:
                case A8:
                    s = A;
                    goto SENS_A_RETURN;
                case B1:
                case B2:
                case B3:
                case B4:
                case B5:
                case B6:
                case B7:
                case B8:
                    s = B;
                    goto SENS_B_C_D_E_RETURN;
                case C1:
                case C2:
                    s = C;
                    goto SENS_B_C_D_E_RETURN;
                case D1:
                case D2:
                case D3:
                case D4:
                case D5:
                case D6:
                case D7:
                case D8:
                    s = D;
                    goto SENS_B_C_D_E_RETURN;
                case E1:
                case E2:
                case E3:
                case E4:
                case E5:
                case E6:
                case E7:
                case E8:
                    s = E;
                    goto SENS_B_C_D_E_RETURN;
                SENS_A_RETURN:
                    return s switch
                    {
                        -5 => 0x5A, // -5
                        -4 => 0x50, // -4
                        -3 => 0x46, // -3
                        -2 => 0x3C, // -2
                        -1 => 0x32, // -1
                        1 => 0x1E,  // +1
                        2 => 0x1A,  // +2
                        3 => 0x17,  // +3
                        4 => 0x14,  // +4
                        5 => 0x0A,  // +5
                        _ => 0x28   // 0
                    };
                SENS_B_C_D_E_RETURN:
                    return s switch
                    {
                        -5 => 0x46, // -5
                        -4 => 0x3C, // -4
                        -3 => 0x32, // -3
                        -2 => 0x28, // -2
                        -1 => 0x1E, // -1
                        1 => 0x0F,  // +1
                        2 => 0x0A,  // +2
                        3 => 0x05,  // +3
                        4 => 0x01,  // +4
                        5 => 0x01,  // +5
                        _ => 0x14   // 0
                    };
                default:
                    return 0x28;
            }
        }

        /// <summary>The upstream <c>RosenLedDevice.BuildSetColorPacket</c>.</summary>
        /// <param name="packet">Receives the packet; ten bytes.</param>
        /// <param name="index">The lamp index.</param>
        /// <param name="color">The lamp color.</param>
        /// <param name="brightness">The brightness factor.</param>
        /// <returns>The packet.</returns>
        internal static ReadOnlySpan<byte> BuildSetColorPacket(Span<byte> packet, int index, Color color, float brightness)
        {
            packet[0] = 0xE0;
            packet[1] = 0x11;
            packet[2] = 0x01;
            packet[3] = 0x05;
            packet[4] = 0x31;
            packet[5] = (byte)index;
            packet[6] = (byte)(color.r * 255 * brightness);
            packet[7] = (byte)(color.g * 255 * brightness);
            packet[8] = (byte)(color.b * 255 * brightness);
            byte checksum = 0;
            for (var i = 1; i < 9; i++)
            {
                checksum += packet[i];
            }
            packet[9] = checksum;
            return packet.Slice(0, 10);
        }

        /// <summary>
        /// The upstream <c>RosenLedDevice.BuildSetColorPacket</c> with channels that are already scaled bytes, so every
        /// byte value can be fed directly.
        /// </summary>
        /// <param name="packet">Receives the packet; ten bytes.</param>
        /// <param name="index">The lamp index.</param>
        /// <param name="r">The red byte.</param>
        /// <param name="g">The green byte.</param>
        /// <param name="b">The blue byte.</param>
        /// <returns>The packet.</returns>
        internal static ReadOnlySpan<byte> BuildScaledSetColorPacket(Span<byte> packet, int index, byte r, byte g, byte b)
        {
            packet[0] = 0xE0;
            packet[1] = 0x11;
            packet[2] = 0x01;
            packet[3] = 0x05;
            packet[4] = 0x31;
            packet[5] = (byte)index;
            packet[6] = r;
            packet[7] = g;
            packet[8] = b;
            byte checksum = 0;
            for (var i = 1; i < 9; i++)
            {
                checksum += packet[i];
            }
            packet[9] = checksum;
            return packet.Slice(0, 10);
        }

        /// <summary>The upstream <c>RosenTouchPanelDevice</c> framing, recording every published frame.</summary>
        internal sealed class TouchPanel
        {
            readonly byte[] _packet = new byte[9];
            int _packetLength;

            /// <summary>Gets the state buffer the upstream device published to.</summary>
            internal InputStateBuffer States { get; } = new(35);

            /// <summary>Gets every published frame as 35 slot bits.</summary>
            internal List<long> Frames { get; } = new();

            /// <summary>Gets whether a window is pending.</summary>
            internal bool InFrame => _packetLength > 0;

            /// <summary>The upstream <c>OnConnected</c> and <c>OnDisconnected</c> framing reset.</summary>
            internal void Reset()
            {
                _packetLength = 0;
            }

            /// <summary>The upstream <c>RosenTouchPanelDevice.Parse</c>.</summary>
            /// <param name="data">The received bytes.</param>
            internal void Parse(ReadOnlySpan<byte> data)
            {
                Span<bool> states = stackalloc bool[35];
                foreach (var value in data)
                {
                    if (_packetLength == 0 && value != (byte)'(')
                    {
                        continue;
                    }
                    _packet[_packetLength++] = value;
                    if (_packetLength != _packet.Length)
                    {
                        continue;
                    }
                    if (_packet[8] == (byte)')')
                    {
                        for (var i = 0; i < 35; i++)
                        {
                            states[i] = (_packet[1 + i / 5] & (1 << (i % 5))) != 0;
                        }
                        // Publish every complete report, including pulses within a single read.
                        States.Publish(states);
                        Frames.Add(ToSlots(states));
                        _packetLength = 0;
                    }
                    else
                    {
                        var nextHeader = _packet.AsSpan(1).IndexOf((byte)'(');
                        if (nextHeader < 0)
                        {
                            _packetLength = 0;
                        }
                        else
                        {
                            nextHeader++;
                            _packetLength -= nextHeader;
                            _packet.AsSpan(nextHeader, _packetLength).CopyTo(_packet);
                        }
                    }
                }
            }

            /// <summary>Packs published states into slot bits.</summary>
            /// <param name="states">The 35 states.</param>
            /// <returns>The slot bits.</returns>
            private static long ToSlots(ReadOnlySpan<bool> states)
            {
                var slots = 0L;
                for (var i = 0; i < states.Length; i++)
                {
                    if (states[i])
                    {
                        slots |= 1L << i;
                    }
                }
                return slots;
            }
        }
    }

    /// <summary>
    /// A verbatim copy of the Android <c>RosenTouchStreamParser</c> before the codec was shared (b38f78008), with the
    /// protocol constants inlined so a change to <see cref="RosenProtocol"/> cannot change this reference.
    /// </summary>
    internal sealed class PreviousAndroidTouchParser
    {
        /// <summary>The body bytes of the frame being read.</summary>
        private readonly byte[] _body = new byte[7];
        /// <summary>The number of body bytes read, or -1 outside a frame.</summary>
        private int _size = -1;

        /// <summary>Gets whether a frame was started and not yet committed or abandoned.</summary>
        internal bool InFrame => _size >= 0;

        /// <summary>Discards a partial frame.</summary>
        internal void Reset()
        {
            _size = -1;
        }

        /// <summary>Consumes bytes up to and including the next committed frame.</summary>
        /// <param name="chunk">The unread bytes; advanced past the consumed bytes.</param>
        /// <param name="sensors">Receives the physical sensors in bits 0 to 33 of a committed frame, otherwise zero.</param>
        /// <returns>True when a frame was committed; false when the chunk is exhausted.</returns>
        internal bool TryRead(ref ReadOnlySpan<byte> chunk, out long sensors)
        {
            sensors = 0;
            while (chunk.Length > 0)
            {
                var value = chunk[0];
                chunk = chunk.Slice(1);
                if (value == 0x28)
                {
                    _size = 0;
                    continue;
                }
                if (value == 0x29)
                {
                    var complete = _size == 7;
                    _size = -1;
                    if (complete)
                    {
                        sensors = Decode();
                        return true;
                    }
                    continue;
                }
                if (_size < 0)
                {
                    continue;
                }
                if (_size < 7 && value <= 31)
                {
                    _body[_size++] = value;
                }
                else
                {
                    _size = -1;
                }
            }
            return false;
        }

        /// <summary>Unpacks the 34 sensor bits of the complete body.</summary>
        /// <returns>The sensors in bits 0 to 33.</returns>
        private long Decode()
        {
            var sensors = 0L;
            for (var i = 0; i < 34; i++)
            {
                var value = _body[i / 5];
                if ((value & (1 << (i % 5))) != 0)
                {
                    sensors |= 1L << i;
                }
            }
            return sensors;
        }
    }
}
