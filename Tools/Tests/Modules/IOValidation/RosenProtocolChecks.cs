#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using MajdataPlay;
using MajdataPlay.IO;
using UnityEngine;

internal static partial class Program
{
    /// <summary>
    /// Checks the pure C# onii-mai codecs and lighting state machines ported from the Java ProtocolTest, LedTest,
    /// LedOutputTest, Io4OutputTest, CeilingOutputTest and LightingHeartbeatTest: every touch sensor, every split point,
    /// malformed streams, IO4 buttons and P1, the published LED vectors, escaped checksums, wrong-source and
    /// wrong-command replies, NAK, timeout, late ACK, the board identity, retry and replay, the cabinet default and the
    /// acknowledged blackout.
    /// </summary>
    static void VerifyOniimaiProtocol()
    {
        OniimaiTouchEveryZone();
        OniimaiTouchSplitsAndConcatenation();
        OniimaiTouchMalformed();
        OniimaiLedVectors();
        OniimaiLedReplyParsing();
        OniimaiIo4Buttons();
        OniimaiLedMapping();
        OniimaiCeilingReport();
        OniimaiCeilingMix();
        OniimaiTerminalBlackout();
        OniimaiLedSessionReplies();
        OniimaiLedSessionTimeouts();
        OniimaiLedSessionLifecycle();
        OniimaiLedSessionCadence();
        OniimaiCeilingLifecycle();
        OniimaiLightingHeartbeat();
        RosenDesktopIo4EveryBitParity();
        RosenDesktopIo4WordAndRandomParity();
        RosenDesktopIo4GoldenSlots();
        RosenDesktopTouchEverySlotParity();
        RosenDesktopTouchEveryBodyByteParity();
        RosenDesktopTouchStreamParity();
        RosenAndroidTouchStreamParity();
        RosenDesktopTouchCommandParity();
        RosenDesktopLedPacketParity();
        RosenLedFramingParity();
        RosenDesktopButtonRingDeviceParity();
        RosenDesktopTouchPanelDeviceParity();
        RosenDesktopTouchInitParity();
        RosenDesktopLedDeviceParity();
    }

    /// <summary>Each of the 34 sensors decodes from a frame fed one byte at a time.</summary>
    static void OniimaiTouchEveryZone()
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
    static void OniimaiTouchSplitsAndConcatenation()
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
    static void OniimaiTouchMalformed()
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
    static void OniimaiLedVectors()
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
    static void OniimaiLedReplyParsing()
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
    static void OniimaiIo4Buttons()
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
    static void OniimaiLedMapping()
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
    static void OniimaiCeilingReport()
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
    static void OniimaiCeilingMix()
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
    static void OniimaiTerminalBlackout()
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
    static void OniimaiLedSessionReplies()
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
    static void OniimaiLedSessionTimeouts()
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
    static void OniimaiLedSessionLifecycle()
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
    static void OniimaiLedSessionCadence()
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
    static void OniimaiCeilingLifecycle()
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
    static void OniimaiLightingHeartbeat()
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
    static void RosenDesktopIo4EveryBitParity()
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
    static void RosenDesktopIo4WordAndRandomParity()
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
    static void RosenDesktopIo4GoldenSlots()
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
    static void RosenDesktopTouchEverySlotParity()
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
    static void RosenDesktopTouchEveryBodyByteParity()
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
    static void RosenDesktopTouchStreamParity()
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
    static void RosenAndroidTouchStreamParity()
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
    static void RosenDesktopTouchCommandParity()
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
    static void RosenDesktopLedPacketParity()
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
    static void RosenLedFramingParity()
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
    static string? DesktopIo4Mismatch(byte[] report, int player)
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
    static bool OnlySlot(bool[] slots, int slot)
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
    static byte[] DesktopTouchFrame(long slots)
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
    static byte[] NoisyTouchStream(System.Random random)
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
    static string? DesktopTouchMismatch(byte[] stream, int[] chunks, int? resetAfter)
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
    static string? AndroidTouchMismatch(byte[] stream, int[] chunks, int? resetAfter)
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
    static byte[] Concat(params byte[][] parts)
    {
        var result = new List<byte>();
        foreach (var part in parts)
        {
            result.AddRange(part);
        }
        return result.ToArray();
    }

    /// <summary>
    /// The refactored desktop button ring publishes exactly what the upstream device published for a random sequence
    /// of IO4 reports of every length around the minimum, for both players and across disconnects: the same live
    /// states and the same edges at every frame.
    /// </summary>
    static void RosenDesktopButtonRingDeviceParity()
    {
        var previousPlayer = IODetector.PlayerIndex;
        try
        {
            string? failure = null;
            var random = new System.Random(12);
            foreach (var player in new[] { 1, 2 })
            {
                IODetector.PlayerIndex = player;
                var device = new RosenButtonRingDevice();
                var upstream = new InputStateBuffer(12);
                for (var i = 0; i < 3000; i++)
                {
                    var report = new byte[random.Next(28, 40)];
                    random.NextBytes(report);
                    device.Feed(report);
                    UpstreamRosenDesktop.ParseButtons(report, player, upstream);
                    if (i % 500 == 499)
                    {
                        device.DisconnectForTest();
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
            IODetector.PlayerIndex = previousPlayer;
        }
    }

    /// <summary>
    /// The refactored desktop touch panel publishes exactly what the upstream device published for random noisy
    /// streams read in random chunks, across disconnects and reconnects: the same live states and the same edges of
    /// all 35 slots at every frame.
    /// </summary>
    static void RosenDesktopTouchPanelDeviceParity()
    {
        string? failure = null;
        var random = new System.Random(36);
        var device = new RosenTouchPanelDevice();
        var upstream = new UpstreamRosenDesktop.TouchPanel();
        for (var i = 0; i < 1500; i++)
        {
            var stream = NoisyTouchStream(random);
            var offset = 0;
            while (offset < stream.Length)
            {
                var size = Math.Min(random.Next(1, 14), stream.Length - offset);
                device.Feed(stream.AsSpan(offset, size));
                upstream.Parse(stream.AsSpan(offset, size));
                offset += size;
            }
            if (i % 250 == 249)
            {
                device.DisconnectForTest();
                upstream.Reset();
                upstream.States.Clear();
            }
            else if (i % 250 == 124)
            {
                device.ReconnectForTest();
                upstream.Reset();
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
        var reconnected = new RosenTouchPanelDevice();
        reconnected.Feed(new byte[] { 40, 1, 2, 3 });
        reconnected.ReconnectForTest();
        reconnected.Feed(new byte[] { 4, 5, 6, 7, 41 });
        Check(!reconnected.IsSensorCurrentlyOn(0), "A reconnect discards a partial touch frame, as upstream did");
        var disconnected = new RosenTouchPanelDevice();
        disconnected.Feed(new byte[] { 40, 1, 2, 3 });
        disconnected.DisconnectForTest();
        disconnected.Feed(new byte[] { 4, 5, 6, 7, 41 });
        Check(!disconnected.IsSensorCurrentlyOn(0), "A disconnect discards a partial touch frame, as upstream did");
    }

    /// <summary>
    /// Connecting the refactored desktop touch panel writes exactly the upstream initialization bytes, command by
    /// command, for both panel sides and sensitivities across and beyond every level of every group.
    /// </summary>
    static void RosenDesktopTouchInitParity()
    {
        var sensitivities = MajEnv.SystemSettings.IO.InputDevice.TouchPanel.Sensitivities;
        var previous = (sensitivities.A, sensitivities.B, sensitivities.C, sensitivities.D, sensitivities.E);
        var previousPlayer = IODetector.PlayerIndex;
        try
        {
            var levelSets = new (short A, short B, short C, short D, short E)[]
            {
                (0, 0, 0, 0, 0), (-5, -4, -3, -2, -1), (1, 2, 3, 4, 5), (5, -5, 6, -6, 0), (-1, 1, -2, 2, 3), (4, 5, -5, 1, -4),
            };
            foreach (var player in new[] { 1, 2 })
            {
                foreach (var levels in levelSets)
                {
                    IODetector.PlayerIndex = player;
                    (sensitivities.A, sensitivities.B, sensitivities.C, sensitivities.D, sensitivities.E) = levels;
                    var device = new RosenTouchPanelDevice();
                    device.ReconnectForTest();
                    var expected = UpstreamRosenDesktop.InitTouchPanelCommands(player, levels);
                    var writes = device.Transport.Writes;
                    var same = writes.Count == expected.Count && expected.Count == 71;
                    for (var i = 0; same && i < expected.Count; i++)
                    {
                        same = OniimaiFixtures.Same(writes[i], Encoding.UTF8.GetBytes(expected[i]));
                    }
                    Check(same, $"Touch initialization P{player} {levels}");
                }
            }
        }
        finally
        {
            (sensitivities.A, sensitivities.B, sensitivities.C, sensitivities.D, sensitivities.E) = previous;
            IODetector.PlayerIndex = previousPlayer;
        }
    }

    /// <summary>
    /// The refactored desktop LED device writes exactly the upstream bytes, write by write, for random frames from a
    /// palette with sync and escape channel values, at several brightness factors with and without the throttler and
    /// across reconnects.
    /// </summary>
    static void RosenDesktopLedDeviceParity()
    {
        var options = MajEnv.SystemSettings.IO.OutputDevice.Led;
        var previous = (options.Brightness, options.Throttler);
        try
        {
            var palette = new[] { 0f, 0.5f, 1f, 224f / 255f, 208f / 255f, 207f / 255f, 1.3f };
            var random = new System.Random(15070);
            foreach (var brightness in new[] { 1f, 0.5f, 0.3f, 1.5f })
            {
                foreach (var throttler in new[] { true, false })
                {
                    options.Brightness = brightness;
                    options.Throttler = throttler;
                    var device = new RosenLedDevice();
                    var upstream = new UpstreamRosenLed(brightness, throttler);
                    var colors = new Color[8];
                    for (var frame = 0; frame < 300; frame++)
                    {
                        var changes = random.Next(0, 4);
                        for (var i = 0; i < changes; i++)
                        {
                            colors[random.Next(8)] = new Color(palette[random.Next(palette.Length)],
                                palette[random.Next(palette.Length)], palette[random.Next(palette.Length)]);
                        }
                        if (frame % 100 == 50)
                        {
                            device.ReconnectForTest();
                            upstream.OnConnected();
                        }
                        device.WriteLeds(colors, 255);
                        device.Tick();
                        upstream.Update(colors);
                    }
                    var writes = device.Transport.Writes;
                    var same = writes.Count == upstream.Writes.Count;
                    for (var i = 0; same && i < writes.Count; i++)
                    {
                        same = OniimaiFixtures.Same(writes[i], upstream.Writes[i]);
                    }
                    Check(same && writes.Count > 300, $"LED writes at brightness {brightness}, throttler {throttler} ({writes.Count})");
                }
            }
        }
        finally
        {
            (options.Brightness, options.Throttler) = previous;
        }
    }

    /// <summary>Reads one state snapshot and formats it for comparison.</summary>
    /// <param name="count">The number of slots.</param>
    /// <param name="read">Reads the live states and the edges since the previous frame.</param>
    /// <returns>The snapshot as text: one character per slot for states, presses and releases.</returns>
    static string ReadSnapshot(int count, Action<bool[], bool[], bool[]> read)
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

    /// <summary>Returns whether an action throws an exception of a type.</summary>
    /// <typeparam name="T">The exception type.</typeparam>
    /// <param name="action">The action.</param>
    /// <returns>True when it threw <typeparamref name="T"/>.</returns>
    static bool Throws<T>(Action action) where T : Exception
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
    static byte[] Fill(int length, byte value)
    {
        var bytes = new byte[length];
        Array.Fill(bytes, value);
        return bytes;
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

/// <summary>
/// The upstream <c>RosenLedDevice.Update</c> loop at origin/dev 6d25b0b2f, recording every serial write: one color
/// packet per lamp that changed (every lamp after a connect or without the throttler), then the commit.
/// </summary>
internal sealed class UpstreamRosenLed
{
    readonly Color[] _lastColors = new Color[8];
    readonly bool _throttler;
    readonly float _brightness;
    bool _forceUpdate = true;

    /// <summary>Creates the loop with the device's configuration.</summary>
    /// <param name="brightness">The configured brightness, clamped to 0 to 1 as the upstream constructor did.</param>
    /// <param name="throttler">Whether unchanged lamps are skipped.</param>
    internal UpstreamRosenLed(float brightness, bool throttler)
    {
        _brightness = Mathf.Clamp01(brightness);
        _throttler = throttler;
    }

    /// <summary>Gets every write, in order.</summary>
    internal List<byte[]> Writes { get; } = new();

    /// <summary>The upstream <c>OnConnected</c>: the next update writes every lamp.</summary>
    internal void OnConnected()
    {
        _forceUpdate = true;
    }

    /// <summary>The upstream <c>Update</c> for one frame of colors.</summary>
    /// <param name="colors">The eight lamp colors.</param>
    internal void Update(ReadOnlySpan<Color> colors)
    {
        Span<byte> packet = stackalloc byte[10];
        var needUpdate = false;
        for (var i = 0; i < colors.Length; i++)
        {
            if (!_forceUpdate && _throttler && _lastColors[i] == colors[i])
            {
                continue;
            }
            Writes.Add(UpstreamRosenDesktop.BuildSetColorPacket(packet, i, colors[i], _brightness).ToArray());
            needUpdate = true;
        }
        if (needUpdate)
        {
            Writes.Add((byte[])UpstreamRosenDesktop.UpdatePacket.Clone());
            colors.CopyTo(_lastColors);
        }
        _forceUpdate = false;
    }
}
