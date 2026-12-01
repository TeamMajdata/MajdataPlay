#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using MajdataPlay.IO;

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
    }

    /// <summary>Each of the 34 sensors decodes from a frame fed one byte at a time.</summary>
    static void OniimaiTouchEveryZone()
    {
        for (var zone = 0; zone < OniimaiProtocol.TouchSensorCount; zone++)
        {
            var parser = new OniimaiTouchStreamParser();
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
            var parser = new OniimaiTouchStreamParser();
            var frames = OniimaiFixtures.ReadTouch(parser, packet.AsSpan(0, split));
            frames.AddRange(OniimaiFixtures.ReadTouch(parser, packet.AsSpan(split)));
            Check(frames.Count == 1 && frames[0] == mask, $"Touch frame split at {split}");
        }
        var stream = new List<byte>();
        stream.AddRange(OniimaiFixtures.TouchFrame(1));
        stream.AddRange(OniimaiFixtures.TouchFrame(0));
        stream.AddRange(OniimaiFixtures.TouchFrame(OniimaiProtocol.TouchSensorMask));
        var all = OniimaiFixtures.ReadTouch(new OniimaiTouchStreamParser(), stream.ToArray());
        Check(all.Count == 3 && all[0] == 1 && all[1] == 0 && all[2] == OniimaiProtocol.TouchSensorMask,
            "Concatenated touch frames decode in order");
    }

    /// <summary>Malformed frames are rejected and the parser resynchronizes on the next start byte.</summary>
    static void OniimaiTouchMalformed()
    {
        var parser = new OniimaiTouchStreamParser();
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
        Check(OniimaiFixtures.Hex(OniimaiProtocol.EncodeLedCommand(17, 0x31, new byte[] { 3, 255, 255, 255 }))
            == "E01101053103FFFFFF48", "Published Mai2LED single LED vector");
        Check(OniimaiFixtures.Hex(OniimaiProtocol.EncodeLedCommand(17, 0x39, new byte[] { 0xD0, 0xD0, 255 }))
            == "E011010439D0CFD0CFFFEE", "Published Mai2LED escape vector");
        Check(OniimaiFixtures.Hex(OniimaiProtocol.EncodeLedCommand(17, 0x3C, Array.Empty<byte>())) == "E01101013C4F",
            "Published LED update vector");
        Check(OniimaiFixtures.Same(OniimaiProtocol.EncodeLedReply(17, 0xF0, 1, 1, new byte[] { 0xD0, 0xE0 }),
            OniimaiFixtures.Ack(17, 0xF0, 1, 1, new byte[] { 0xD0, 0xE0 })), "Reply encoder matches the independent ACK builder");
        Check(Throws<ArgumentOutOfRangeException>(() => OniimaiProtocol.EncodeLedCommand(0, 0x31, Array.Empty<byte>())),
            "Node 0 is rejected");
        Check(Throws<ArgumentOutOfRangeException>(() => OniimaiProtocol.EncodeLedCommand(17, 0x31, new byte[255])),
            "Payloads over 254 bytes are rejected");
        var longest = OniimaiProtocol.EncodeLedCommand(255, 0xE0, Fill(254, 0xE0));
        Check(longest.Length <= OniimaiProtocol.LedMaxEncodedLength, "The longest escaped command fits the bound");
    }

    /// <summary>Replies are validated across chunk boundaries: checksum, destination, escaping and payload.</summary>
    static void OniimaiLedReplyParsing()
    {
        var ack = new byte[] { 0xE0, 1, 17, 3, 1, 0x3C, 1, 0x53 };
        var parser = new OniimaiLedReplyParser();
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
        Check(OniimaiProtocol.TryDecodeIo4(io4, 0, out var buttons) && buttons == 0, "IO4 active-low idle");
        io4[29] &= unchecked((byte)~4);
        Check(OniimaiProtocol.TryDecodeIo4(io4, 0, out buttons) && buttons == 1, "IO4 button 1");
        Check(!OniimaiProtocol.TryDecodeIo4(new byte[16], 0, out buttons) && buttons == 0, "Unknown HID report not guessed");
        var wrongId = OniimaiFixtures.Io4Report(0, false);
        wrongId[0] = 2;
        Check(!OniimaiProtocol.TryDecodeIo4(wrongId, 0, out _), "IO4 report ID 2 is rejected");
        io4 = OniimaiFixtures.Io4Report(0, false);
        Check(OniimaiProtocol.TryDecodeIo4(io4, 0, out buttons) && (buttons & 256) == 0, "IO4 P1 idle");
        io4[29] |= 2;
        Check(OniimaiProtocol.TryDecodeIo4(io4, 0, out buttons) && buttons == 256, "IO4 P1 active high independent of button bank");
        io4[29] &= unchecked((byte)~2);
        Check(OniimaiProtocol.TryDecodeIo4(io4, 0, out buttons) && buttons == 0, "IO4 P1 release");
        io4[29] |= 64;
        Check(OniimaiProtocol.TryDecodeIo4(io4, 0, out buttons) && (buttons & 256) == 0, "IO4 P2 is not P1");
        for (var i = 0; i < 8; i++)
        {
            Check(OniimaiProtocol.TryDecodeIo4(OniimaiFixtures.Io4Report(1 << i, false), 0, out buttons) && buttons == 1 << i,
                $"IO4 ring button {i + 1}");
        }
        Check(Throws<ArgumentOutOfRangeException>(() => OniimaiProtocol.TryDecodeIo4(io4, 2, out _)), "IO4 bank 2 is rejected");
    }

    /// <summary>Game-to-physical lamp mapping, brightness rounding, the FET level and LED index validation.</summary>
    static void OniimaiLedMapping()
    {
        var colors = new[] { 0xFF0000, 0x00FF00, 0x0000FF, 0x123456, 0xD0E001, 0xFFFFFF, 0, 0xABCDEF, 0x805030 };
        var frame = new int[9];
        OniimaiProtocol.MapRingFrame(colors, 100, 0, false, frame);
        Check(OniimaiFixtures.Same(frame.AsSpan(0, 8), colors.AsSpan(0, 8)), "default button ordering");
        foreach (var reverse in new[] { false, true })
        {
            for (var rotation = 0; rotation < 8; rotation++)
            {
                OniimaiProtocol.MapRingFrame(colors, 100, rotation, reverse, frame);
                for (var i = 0; i < 8; i++)
                {
                    var lamp = (((rotation + (reverse ? -i : i)) % 8) + 8) % 8;
                    Check(frame[lamp] == colors[i], "mapping bijection");
                }
            }
        }
        OniimaiProtocol.MapRingFrame(colors, 100, -9, false, frame);
        Check(frame[7] == colors[0], "negative rotations wrap");
        Check(OniimaiProtocol.ScaleColor(0xFF8040, 50) == 0x804020, "rounded brightness");
        Check(OniimaiProtocol.ScaleColor(0xFFFFFF, -1) == 0, "clamp dark");
        Check(OniimaiProtocol.ScaleColor(0xABCDEF, 101) == 0xABCDEF, "clamp bright");
        OniimaiProtocol.MapRingFrame(colors, 50, 0, false, frame);
        Check(frame[8] == 64, "ring luminance to FET");
        var payload = new byte[4];
        for (var i = 0; i < 32; i++)
        {
            OniimaiProtocol.EncodeLedColor(i, 0xD0E0FF, payload);
            Check(payload[0] == i && payload[1] == 0xD0 && payload[2] == 0xE0 && payload[3] == 0xFF, "valid indices");
        }
        Check(Throws<ArgumentOutOfRangeException>(() => OniimaiProtocol.EncodeLedColor(32, 0, new byte[4])), "invalid LED range");
        Check(OniimaiProtocol.IsLedBoardIdentity(Encoding.ASCII.GetBytes("15070-04xx"))
            && !OniimaiProtocol.IsLedBoardIdentity(Encoding.ASCII.GetBytes("15070-0"))
            && !OniimaiProtocol.IsLedBoardIdentity(Encoding.ASCII.GetBytes("15070-05")), "LED board identity");
    }

    /// <summary>The IO4 ceiling report layout, following whowechina/mai_pico firmware/src/hid.c.</summary>
    static void OniimaiCeilingReport()
    {
        var frame = new byte[64];
        OniimaiProtocol.EncodeCeilingReport(0x12D0E0, frame);
        Check(OniimaiFixtures.Same(frame.AsSpan(0, 10), new byte[] { 0x10, 0x41, 0xFC, 0, 0x12, 0x12, 0xD0, 0xD0, 0xE0, 0xE0 }),
            "published RGB report layout, both players, no CDC escaping");
        for (var i = 10; i < 64; i++)
        {
            Check(frame[i] == 0, $"reserved byte {i}");
        }
        var argb = new byte[64];
        OniimaiProtocol.EncodeCeilingReport(unchecked((int)0xFF12D0E0), argb);
        Check(OniimaiFixtures.Same(frame, argb), "ARGB alpha ignored");
        var r = new byte[64];
        var g = new byte[64];
        var b = new byte[64];
        for (var value = 0; value < 256; value++)
        {
            OniimaiProtocol.EncodeCeilingReport(value << 16, r);
            OniimaiProtocol.EncodeCeilingReport(value << 8, g);
            OniimaiProtocol.EncodeCeilingReport(value, b);
            Check(r[4] == value && r[5] == value && r[6] == 0 && r[8] == 0, $"red {value}");
            Check(g[6] == value && g[7] == value && g[4] == 0 && g[8] == 0, $"green {value}");
            Check(b[8] == value && b[9] == value && b[4] == 0 && b[6] == 0, $"blue {value}");
        }
        r[0] = 0;
        OniimaiProtocol.EncodeCeilingReport(0, r);
        Check(r[0] == 0x10 && r[4] == 0, "a reused buffer is rewritten completely");
        Check(Throws<ArgumentException>(() => OniimaiProtocol.EncodeCeilingReport(0, new byte[63])), "ceiling reports are 64 bytes");
    }

    /// <summary>The ceiling color is the rounded mean of the ring lamps, independent of the cabinet light.</summary>
    static void OniimaiCeilingMix()
    {
        var frame = new int[9];
        Array.Fill(frame, 0xFF0000);
        frame[8] = 0xFFFFFF;
        Check(OniimaiProtocol.CeilingColor(frame) == 0xFF0000, "cabinet white does not wash out speaker RGB");
        for (var i = 4; i < 8; i++)
        {
            frame[i] = 0x0000FF;
        }
        Check(OniimaiProtocol.CeilingColor(frame) == 0x800080, "equal red and blue lamps mix to purple");
        Array.Fill(frame, 0);
        frame[8] = 0xFFFFFF;
        Check(OniimaiProtocol.CeilingColor(frame) == 0, "all button lamps off clears RGB independently of FET");
        Check(Throws<ArgumentException>(() => OniimaiProtocol.CeilingColor(new int[8])), "ceiling mix needs nine colors");
    }

    /// <summary>The fixed terminal blackout carries the exact acknowledgement of every step.</summary>
    static void OniimaiTerminalBlackout()
    {
        var steps = OniimaiProtocol.CreateTerminalBlackout(17, 0, false);
        Check(steps.Count == 9, "the ring blackout is eight lamps and the commit");
        for (var i = 0; i < 8; i++)
        {
            var body = OniimaiFixtures.Decode(steps[i].Packet);
            Check(body[3] == 0x31 && body[4] == i && body[5] == 0 && body[6] == 0 && body[7] == 0, $"blackout lamp {i}");
        }
        Check(OniimaiFixtures.Decode(steps[8].Packet)[3] == 0x3C, "blackout commit");
        var parser = new OniimaiLedReplyParser();
        foreach (var step in steps)
        {
            Check(OniimaiFixtures.Same(step.ExpectedReply, OniimaiFixtures.Ack(17, step.Command, 1, 1, Array.Empty<byte>())),
                "the expected blackout ACK is the complete success reply");
            var reply = new ReadOnlySpan<byte>(step.ExpectedReply);
            Check(parser.TryRead(ref reply, out var parsed) && parsed.IsSuccess && parsed.Command == step.Command
                && parsed.Source == 17, "the expected blackout ACK parses");
        }
        var cabinet = OniimaiProtocol.CreateTerminalBlackout(17, 0, true);
        var last = OniimaiFixtures.Decode(cabinet[9].Packet);
        Check(cabinet.Count == 10 && last[3] == 0x39 && last[4] == 0 && last[5] == 0 && last[6] == 0,
            "an enabled cabinet light is switched off last");
        Check(!OniimaiAndroidUsbDriver.CabinetLightEnabled, "the shipped profile leaves the cabinet light off");
        Check(Throws<ArgumentOutOfRangeException>(() => OniimaiProtocol.CreateTerminalBlackout(17, 25, false)),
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
        Check(rig.RunUntil(() => rig.Rgb(1) == 0x800000 && rig.Rgb(0) == OniimaiProtocol.ScaleColor(0x112233, 50)),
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
            spaced &= commits[i] - commits[i - 1] >= OniimaiLedSession.FrameIntervalMs;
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
            interval &= probes[i] - probes[i - 1] >= OniimaiLedSession.HealthProbeIntervalMs
                && probes[i] - probes[i - 1] < OniimaiLedSession.HealthProbeIntervalMs + 40;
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
        Check(stale.RunUntil(() => stale.Rgb(0) == 0) && stale.Now - submitted >= OniimaiLedSession.FreshnessMs
            && stale.Now - submitted < OniimaiLedSession.FreshnessMs + 40, "an unrenewed frame goes dark after one second");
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
        Check(rig.RunUntil(() => rig.Output.State == OniimaiCeilingOutput.StateFailed), "output failure is reported");
        var failedAt = rig.Transport.Attempts;
        rig.Run(1990);
        Check(rig.Transport.Attempts == failedAt, "a failed ceiling write waits 2 s before retrying");
        Check(!rig.Output.IsReady, "a failed ceiling is not ready");
        rig.Handle = 2;
        rig.Output.SubmitFrame(frame, rig.Now);
        Check(rig.RunUntil(() => rig.Transport.Rgb == 0x204080 && rig.Transport.LastHandle == 2),
            "new IO4 handle restores latest colour");
        rig.Handle = 0;
        Check(rig.RunUntil(() => rig.Output.State == OniimaiCeilingOutput.StateWaiting), "no IO4 handle is reported as waiting");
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
