#nullable enable
using System;
using MajdataPlay.IO;
using UnityEngine;

internal static partial class Program
{
    /// <summary>
    /// Checks the shared Dao HID codec: input bit mapping for numbered and unnumbered reports, longer and short reports,
    /// output report framing, truncation and padding, argument validation, and byte-for-byte equality with the
    /// previous inline standalone implementations over randomized reports.
    /// </summary>
    static void VerifyDaoProtocol()
    {
        VerifyDaoProtocolInputMapping();
        VerifyDaoProtocolInputEquivalence();
        VerifyDaoProtocolOutput();
        VerifyDaoProtocolOutputEquivalence();
    }

    /// <summary>Checks every Dao input bit, the report-ID slot, longer reports and short reports.</summary>
    static void VerifyDaoProtocolInputMapping()
    {
        foreach (var reportId in new byte[] { 0, 1 })
        {
            var sensors = new bool[35];
            var buttons = new bool[12];
            var report = new byte[8];
            report[0] = reportId;
            Check(DaoProtocol.TryDecodeInput(report, sensors, buttons), $"Dao decodes an 8-byte report with report ID {reportId}");
            Check(Array.IndexOf(sensors, true) < 0 && Array.IndexOf(buttons, true) < 0, "An empty Dao report releases everything");

            for (var bit = 0; bit < 8; bit++)
            {
                report = new byte[8];
                report[0] = reportId;
                report[1] = (byte)(1 << bit);
                report[2] = (byte)(1 << bit);
                report[4] = (byte)(1 << bit);
                report[5] = (byte)(1 << bit);
                report[6] = (byte)(1 << bit);
                DaoProtocol.TryDecodeInput(report, sensors, buttons);
                Check(sensors[bit] && sensors[bit + 8] && sensors[bit + 18] && sensors[bit + 26],
                    $"Dao payload bytes 0/1/3/4 bit {bit} map to A/B/D/E sensors");
                Check(buttons[bit], $"Dao payload byte 5 bit {bit} maps to ring button {bit}");
            }

            var cMasks = new (byte Mask, int Sensor)[] { (1, 16), (2, 17) };
            foreach (var (mask, sensor) in cMasks)
            {
                report = new byte[8];
                report[0] = reportId;
                report[3] = mask;
                DaoProtocol.TryDecodeInput(report, sensors, buttons);
                Check(sensors[sensor] && sensors[16] != sensors[17], $"Dao payload byte 2 mask {mask} maps to C sensor {sensor}");
            }

            var functionMasks = new (byte Mask, int Button)[] { (4, 8), (8, 9), (1, 10), (2, 11) };
            foreach (var (mask, button) in functionMasks)
            {
                report = new byte[8];
                report[0] = reportId;
                report[7] = mask;
                DaoProtocol.TryDecodeInput(report, sensors, buttons);
                var only = buttons[button];
                for (var i = 8; i < 12; i++)
                {
                    only &= i == button || !buttons[i];
                }
                Check(only, $"Dao payload byte 6 mask {mask} maps only to button {button}");
            }
        }

        var longReport = new byte[64];
        longReport[1] = 1;
        longReport[6] = 128;
        longReport[63] = 255;
        var longSensors = new bool[35];
        var longButtons = new bool[12];
        longSensors[34] = true;
        Check(DaoProtocol.TryDecodeInput(longReport, longSensors, longButtons) && longSensors[0] && longButtons[7],
            "Dao accepts a 64-byte report and ignores trailing bytes");
        Check(longSensors[34], "Dao decoding leaves the reserved sensor slot unchanged");

        var held = new bool[35];
        var heldButtons = new bool[12];
        held[3] = true;
        heldButtons[3] = true;
        Check(!DaoProtocol.TryDecodeInput(new byte[7], held, heldButtons), "Dao rejects a 7-byte report");
        Check(held[3] && heldButtons[3], "A rejected Dao report leaves the previous states unchanged");
        CheckThrows<ArgumentException>(() => DaoProtocol.TryDecodeInput(new byte[8], new bool[33], new bool[12]),
            "Dao rejects a sensor span shorter than 34 slots");
        CheckThrows<ArgumentException>(() => DaoProtocol.TryDecodeInput(new byte[8], new bool[34], new bool[11]),
            "Dao rejects a button span shorter than 12 slots");
    }

    /// <summary>Checks that the shared decoder matches the previous inline standalone decoder over random reports.</summary>
    static void VerifyDaoProtocolInputEquivalence()
    {
        var random = new System.Random(4644);
        var mismatches = 0;
        for (var round = 0; round < 2000; round++)
        {
            var report = new byte[8 + random.Next(57)];
            random.NextBytes(report);
            var sensors = new bool[35];
            var buttons = new bool[12];
            DaoProtocol.TryDecodeInput(report, sensors, buttons);
            var expectedSensors = new bool[35];
            var expectedButtons = new bool[12];
            LegacyDaoDecode(report, expectedSensors, expectedButtons);
            if (!sensors.AsSpan().SequenceEqual(expectedSensors) || !buttons.AsSpan().SequenceEqual(expectedButtons))
            {
                mismatches++;
            }
        }
        Check(mismatches == 0, "Dao shared decoder matches the previous standalone decoder for 2000 random reports");
    }

    /// <summary>Checks output report framing, clearing, truncation, brightness scaling and argument validation.</summary>
    static void VerifyDaoProtocolOutput()
    {
        var colors = new Color[8];
        colors[0] = new Color(1, 0, 0);
        colors[1] = new Color(0, 1, 0);
        colors[2] = new Color(0, 0, 1);
        colors[3] = new Color(.999f, .5f, .001f);
        var buffer = new byte[64];
        buffer.AsSpan().Fill(0xAA);
        DaoProtocol.EncodeOutput(buffer, 3, colors, 200, 1f);
        Check(buffer[0] == 3, "Dao output report ID is at index 0");
        Check(buffer[1] == 255 && buffer[2] == 0 && buffer[3] == 0, "Dao LED 1 is written as R, G, B");
        Check(buffer[5] == 255 && buffer[9] == 255, "Dao LEDs 2 and 3 follow as RGB triples");
        Check(buffer[10] == 254 && buffer[11] == 127 && buffer[12] == 0, "Dao output channels truncate toward zero");
        Check(buffer[25] == 200, "Dao cabinet brightness drives the circle light at index 25");
        Check(buffer[26] == 200 && buffer[27] == 200, "Dao cabinet brightness drives the body and side lights at 26 and 27");
        Check(buffer[28] == 200 && buffer[29] == 200 && buffer[30] == 200,
            "Dao cabinet brightness drives the billboard white at 28 to 30");
        var padded = true;
        for (var i = 31; i < buffer.Length; i++)
        {
            padded &= buffer[i] == 0;
        }
        Check(padded, "Dao output clears every byte after the billboard, including the indicators at 31");

        var full = new byte[64];
        DaoProtocol.EncodeOutput(full, 1, new Color[8], 0x80, 1f);
        Check(full[25] == 0x80 && full[26] == 0x80 && full[27] == 0x80 && full[28] == 0x80 && full[29] == 0x80
            && full[30] == 0x80 && full[31] == 0, "Dao 64-byte output writes 80 at bytes 25 to 30 and clears 31");
        var noBillboard = new byte[30];
        DaoProtocol.EncodeOutput(noBillboard, 1, new Color[8], 0x80, 1f);
        Check(noBillboard[27] == 0x80 && noBillboard[28] == 0 && noBillboard[29] == 0,
            "Dao 30-byte output has no room for the whole billboard triple");
        var compact = new byte[26];
        DaoProtocol.EncodeOutput(compact, 1, new Color[8], 0x80, 1f);
        Check(compact[0] == 1 && compact[25] == 0x80, "Dao 26-byte output writes 80 at byte 25 without overflowing");
        var partial = new byte[27];
        DaoProtocol.EncodeOutput(partial, 1, new Color[8], 0x80, 1f);
        Check(partial[25] == 0x80 && partial[26] == 0, "Dao 27-byte output carries only the circle brightness");

        var minimal = new byte[26];
        DaoProtocol.EncodeOutput(minimal, 0, colors, 255, .5f);
        Check(minimal[0] == 0 && minimal[1] == 127 && minimal[25] == 127, "Dao unnumbered 26-byte output scales by brightness");
        CheckThrows<ArgumentException>(() => DaoProtocol.EncodeOutput(new byte[25], 0, colors, 0, 1f),
            "Dao rejects an output buffer shorter than 26 bytes");
        CheckThrows<ArgumentException>(() => DaoProtocol.EncodeOutput(new byte[26], 0, new Color[7], 0, 1f),
            "Dao rejects fewer than 8 ring colors");
    }

    /// <summary>
    /// Checks that the shared encoder matches the previous inline standalone encoder over random colors, extended to
    /// the body and side brightness in reports of at least 28 bytes.
    /// </summary>
    static void VerifyDaoProtocolOutputEquivalence()
    {
        var random = new System.Random(3727);
        var mismatches = 0;
        for (var round = 0; round < 2000; round++)
        {
            var colors = new Color[8];
            for (var i = 0; i < colors.Length; i++)
            {
                colors[i] = new Color((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
            }
            var cabinet = (byte)random.Next(256);
            var brightness = (float)random.NextDouble();
            var reportId = (byte)random.Next(3);
            var length = 26 + random.Next(39);
            var actual = new byte[length];
            var expected = new byte[length];
            random.NextBytes(actual);
            actual.AsSpan().CopyTo(expected);
            DaoProtocol.EncodeOutput(actual, reportId, colors, cabinet, brightness);
            LegacyDaoEncode(expected, reportId, colors, cabinet, brightness);
            // The shared encoder extends the former one: a report with room for them carries the body and side
            // brightness too.
            if (length >= DaoProtocol.FullCabinetReportLength)
            {
                expected[26] = expected[25];
                expected[27] = expected[25];
            }
            // A report with room for the whole triple also carries the white billboard.
            if (length >= DaoProtocol.BillboardReportLength)
            {
                expected[28] = expected[25];
                expected[29] = expected[25];
                expected[30] = expected[25];
            }
            if (!actual.AsSpan().SequenceEqual(expected))
            {
                mismatches++;
            }
        }
        Check(mismatches == 0,
            "Dao shared encoder matches the previous standalone encoder, extended to the body, side and billboard lights, for 2000 frames");
    }

    /// <summary>The input decoding that <c>DaoCompositeDevice.Parse</c> performed inline before the codec extraction.</summary>
    /// <param name="report">The input report, at least 8 bytes.</param>
    /// <param name="touch">Receives the physical touch states.</param>
    /// <param name="states">Receives the button states.</param>
    static void LegacyDaoDecode(ReadOnlySpan<byte> report, bool[] touch, bool[] states)
    {
        var data = report.Slice(1);
        for (var i = 0; i < 8; i++)
        {
            states[i] = (data[5] & (1 << i)) != 0;
        }
        states[8] = (data[6] & 4) != 0;
        states[9] = (data[6] & 8) != 0;
        states[10] = (data[6] & 1) != 0;
        states[11] = (data[6] & 2) != 0;
        for (var i = 0; i < 8; i++)
        {
            touch[i] = (data[0] & (1 << i)) != 0;
            touch[i + 8] = (data[1] & (1 << i)) != 0;
            touch[i + 18] = (data[3] & (1 << i)) != 0;
            touch[i + 26] = (data[4] & (1 << i)) != 0;
        }
        touch[16] = (data[2] & 1) != 0;
        touch[17] = (data[2] & 2) != 0;
    }

    /// <summary>The output encoding that <c>DaoLedOutput.BuildUpdatePacket</c> performed inline before the codec extraction.</summary>
    /// <param name="packet">The output report buffer.</param>
    /// <param name="reportId">The output report ID.</param>
    /// <param name="colors">The ring colors.</param>
    /// <param name="cabinetBrightness">The cabinet brightness.</param>
    /// <param name="brightness">The global brightness factor.</param>
    static void LegacyDaoEncode(Span<byte> packet, byte reportId, ReadOnlySpan<Color> colors, byte cabinetBrightness, float brightness)
    {
        packet.Clear();
        packet[0] = reportId;
        for (var i = 0; i < 8; i++)
        {
            var color = colors[i];
            var offset = 1 + i * 3;
            packet[offset] = (byte)(color.r * 255 * brightness);
            packet[offset + 1] = (byte)(color.g * 255 * brightness);
            packet[offset + 2] = (byte)(color.b * 255 * brightness);
        }
        packet[25] = (byte)(cabinetBrightness * brightness);
    }
}
