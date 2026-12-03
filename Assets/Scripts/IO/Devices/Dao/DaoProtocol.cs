#nullable enable
using System;
using UnityEngine;

namespace MajdataPlay.IO
{
    /// <summary>
    /// Decodes Dao (Maimoller) HID input reports and encodes its LED output reports. The codec has no transport
    /// dependency, so the standalone HidSharp device and the Android USB host transport share it.
    /// </summary>
    internal static class DaoProtocol
    {
        /// <summary>The shortest accepted input report, including the report-ID byte at index 0.</summary>
        internal const int MinInputReportLength = 8;
        /// <summary>The number of physical touch sensors decoded from an input report: A, B, D and E with 8 each, C with 2.</summary>
        internal const int SensorCount = 34;
        /// <summary>The number of button slots decoded from an input report, ordered like <see cref="ButtonZone"/>.</summary>
        internal const int ButtonCount = 12;
        /// <summary>The shortest output report: the report ID, 8 RGB triples and the circle brightness.</summary>
        internal const int MinOutputReportLength = 26;
        /// <summary>The shortest output report that also carries the body and side brightness.</summary>
        internal const int FullCabinetReportLength = 28;
        /// <summary>The shortest output report that also carries the billboard (top light) RGB color.</summary>
        internal const int BillboardReportLength = 31;
        /// <summary>The number of ring LEDs encoded in an output report.</summary>
        internal const int RingLedCount = 8;

        /// <summary>The output report offset of the circle brightness byte.</summary>
        private const int CircleBrightnessOffset = 25;
        /// <summary>The output report offset of the body brightness byte.</summary>
        private const int BodyBrightnessOffset = 26;
        /// <summary>The output report offset of the side brightness byte.</summary>
        private const int SideBrightnessOffset = 27;
        /// <summary>The output report offset of the billboard (top light) RGB triple.</summary>
        private const int BillboardOffset = 28;

        /// <summary>
        /// Decodes one normalized input report. Byte 0 is the report ID (zero for an unnumbered report); the payload
        /// that follows holds sensors A and B in bytes 0 and 1, C1 and C2 in bits 0 and 1 of byte 2, sensors D and E in
        /// bytes 3 and 4, the eight ring buttons in byte 5, and buttons 8 to 11 in byte 6. Longer reports are accepted.
        /// </summary>
        /// <param name="report">The input report, including the report-ID byte.</param>
        /// <param name="sensors">Receives the physical touch states 0 to 33; later entries are left unchanged.</param>
        /// <param name="buttons">Receives the 12 button states.</param>
        /// <returns>True when the report was decoded; false when it is shorter than <see cref="MinInputReportLength"/>.</returns>
        /// <exception cref="ArgumentException">
        /// <paramref name="sensors"/> has fewer than <see cref="SensorCount"/> or <paramref name="buttons"/> fewer than
        /// <see cref="ButtonCount"/> entries.
        /// </exception>
        internal static bool TryDecodeInput(ReadOnlySpan<byte> report, Span<bool> sensors, Span<bool> buttons)
        {
            if (sensors.Length < SensorCount)
            {
                throw new ArgumentException($"Dao input needs at least {SensorCount} sensor slots.", nameof(sensors));
            }
            if (buttons.Length < ButtonCount)
            {
                throw new ArgumentException($"Dao input needs at least {ButtonCount} button slots.", nameof(buttons));
            }
            if (report.Length < MinInputReportLength)
            {
                return false;
            }
            var data = report.Slice(1);
            for (var i = 0; i < 8; i++)
            {
                buttons[i] = (data[5] & (1 << i)) != 0;
            }
            buttons[8] = (data[6] & 4) != 0;
            buttons[9] = (data[6] & 8) != 0;
            buttons[10] = (data[6] & 1) != 0;
            buttons[11] = (data[6] & 2) != 0;

            for (var i = 0; i < 8; i++)
            {
                sensors[i] = (data[0] & (1 << i)) != 0;
                sensors[i + 8] = (data[1] & (1 << i)) != 0;
                sensors[i + 18] = (data[3] & (1 << i)) != 0;
                sensors[i + 26] = (data[4] & (1 << i)) != 0;
            }
            sensors[16] = (data[2] & 1) != 0;
            sensors[17] = (data[2] & 2) != 0;
            return true;
        }

        /// <summary>
        /// Encodes one LED output report. The whole buffer is cleared, the report ID is written at index 0, the eight ring
        /// colors follow as RGB triples at indices 1 to 24, and two independent cabinet field groups carry the cabinet
        /// brightness:
        /// <list type="bullet">
        /// <item>the circle, body and side brightness bytes at indices 25, 26 and 27; the body and side bytes only in a
        /// buffer of at least <see cref="FullCabinetReportLength"/> bytes;</item>
        /// <item>the billboard RGB triple at indices 28 to 30, set to white, only in a buffer of at least
        /// <see cref="BillboardReportLength"/> bytes.</item>
        /// </list>
        /// Both groups are written together; which lamp each one drives on a given controller is not assumed here. Every
        /// channel is scaled by <paramref name="brightness"/> and truncated to a byte; the remaining bytes, including the
        /// indicator byte at index 31, stay zero.
        /// </summary>
        /// <param name="buffer">The descriptor-sized output report buffer, at least <see cref="MinOutputReportLength"/> bytes.</param>
        /// <param name="reportId">The output report ID, or zero for an unnumbered report.</param>
        /// <param name="ringColors">The ring colors, at least <see cref="RingLedCount"/> entries.</param>
        /// <param name="cabinetBrightness">The cabinet light brightness, 0 to 255.</param>
        /// <param name="brightness">The global LED brightness factor applied to every channel, 0 to 1.</param>
        /// <exception cref="ArgumentException">
        /// <paramref name="buffer"/> is shorter than <see cref="MinOutputReportLength"/> bytes, or
        /// <paramref name="ringColors"/> has fewer than <see cref="RingLedCount"/> entries.
        /// </exception>
        internal static void EncodeOutput(Span<byte> buffer, byte reportId, ReadOnlySpan<Color> ringColors,
                                          byte cabinetBrightness, float brightness)
        {
            if (buffer.Length < MinOutputReportLength)
            {
                throw new ArgumentException($"Dao output reports need at least {MinOutputReportLength} bytes.", nameof(buffer));
            }
            if (ringColors.Length < RingLedCount)
            {
                throw new ArgumentException($"Dao output needs at least {RingLedCount} ring colors.", nameof(ringColors));
            }
            buffer.Clear();
            buffer[0] = reportId;
            for (var i = 0; i < RingLedCount; i++)
            {
                var color = ringColors[i];
                var offset = 1 + (i * 3);
                buffer[offset] = (byte)(color.r * 255 * brightness);
                buffer[offset + 1] = (byte)(color.g * 255 * brightness);
                buffer[offset + 2] = (byte)(color.b * 255 * brightness);
            }
            var cabinet = (byte)(cabinetBrightness * brightness);
            buffer[CircleBrightnessOffset] = cabinet;
            if (buffer.Length >= FullCabinetReportLength)
            {
                buffer[BodyBrightnessOffset] = cabinet;
                buffer[SideBrightnessOffset] = cabinet;
            }
            if (buffer.Length >= BillboardReportLength)
            {
                buffer[BillboardOffset] = cabinet;
                buffer[BillboardOffset + 1] = cabinet;
                buffer[BillboardOffset + 2] = cabinet;
            }
        }
    }
}
