#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using MajdataPlay.IO;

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
