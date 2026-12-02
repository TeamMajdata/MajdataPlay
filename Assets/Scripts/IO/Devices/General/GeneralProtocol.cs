#nullable enable
using System;
using System.Collections.Generic;

namespace MajdataPlay.IO
{
    /// <summary>
    /// The wire formats of General controllers, such as onii-mai and mai_pico: the serial touch sensor stream, the SEGA
    /// IO4 input report, the Mai2LED / BD15070-04 lighting board frames, the IO4 ceiling (banner) light output report and
    /// the controller keyboard maps. No vendor code is bundled; the formats follow whowechina/mai_pico
    /// <c>firmware/src</c> (<c>hid.c</c>, <c>io.c</c>, <c>usb_descriptors.c</c>, <c>board_defs.h</c>) and are
    /// corroborated by onii.cc and Sucareto/Mai2Touch. The codecs take spans and integers only, so the Android USB host,
    /// a future Windows driver and the standalone validation harness share them.
    /// </summary>
    internal static class GeneralProtocol
    {
        /// <summary>The number of physical touch sensors in a touch frame: A1 to A8, B1 to B8, C1, C2, D1 to D8 and E1 to E8.</summary>
        internal const int TouchSensorCount = 34;
        /// <summary>The mask of every physical touch sensor bit.</summary>
        internal const long TouchSensorMask = (1L << TouchSensorCount) - 1;
        /// <summary>The number of body bytes between the delimiters of a touch frame.</summary>
        internal const int TouchBodyLength = 7;
        /// <summary>The number of sensor bits each touch body byte carries.</summary>
        internal const int TouchBitsPerByte = 5;
        /// <summary>The largest valid touch body byte.</summary>
        internal const int TouchMaxBodyValue = 31;
        /// <summary>The byte that starts a touch frame, <c>(</c>.</summary>
        internal const byte TouchFrameStart = 0x28;
        /// <summary>The byte that commits a touch frame, <c>)</c>.</summary>
        internal const byte TouchFrameEnd = 0x29;
        /// <summary>The touch stream baud rate.</summary>
        internal const int TouchBaudRate = 9600;

        /// <summary>The length of an IO4 input report, including the report ID.</summary>
        internal const int Io4ReportLength = 64;
        /// <summary>The report ID of an IO4 input report.</summary>
        internal const byte Io4ReportId = 1;
        /// <summary>The report offset of the little-endian button word of bank 0; bank 1 follows it.</summary>
        internal const int Io4ButtonWordOffset = 29;
        /// <summary>The report offset of the byte holding the active-high P1 function switch.</summary>
        internal const int Io4FunctionByteOffset = 29;
        /// <summary>The mask of the P1 function switch in <see cref="Io4FunctionByteOffset"/>.</summary>
        internal const int Io4P1Mask = 2;
        /// <summary>The number of IO4 button banks.</summary>
        internal const int Io4BankCount = 2;
        /// <summary>The number of ring buttons decoded from a bank.</summary>
        internal const int Io4RingButtonCount = 8;
        /// <summary>The bit of the decoded button mask that holds P1; bits 0 to 7 are A1 to A8.</summary>
        internal const int Io4P1Bit = 8;
        /// <summary>The bit of the decoded button mask that holds the Test switch.</summary>
        internal const int Io4TestBit = 9;
        /// <summary>The bit of the decoded button mask that holds the Service switch.</summary>
        internal const int Io4ServiceBit = 10;
        /// <summary>The active-high bit of the Test switch in the bank word.</summary>
        internal const int Io4TestWordBit = 9;
        /// <summary>The active-high bit of the Service switch in the bank word.</summary>
        internal const int Io4ServiceWordBit = 6;

        /// <summary>
        /// The number of keys of a controller keyboard map: A1 to A8, then Test, Service, Select and Coin, in the
        /// firmware's button order.
        /// </summary>
        internal const int KeyMapLength = 12;
        /// <summary>The managed button slot of the Test switch, <see cref="ButtonZone.Test"/>.</summary>
        internal const int TestButtonSlot = (int)ButtonZone.Test;
        /// <summary>The managed button slot of the P1 select switch, <see cref="ButtonZone.P1"/>.</summary>
        internal const int P1ButtonSlot = (int)ButtonZone.P1;
        /// <summary>The managed button slot of the Service switch, <see cref="ButtonZone.Service"/>.</summary>
        internal const int ServiceButtonSlot = (int)ButtonZone.Service;
        /// <summary>The Android key code of the numeric keypad multiply key, <c>KEYCODE_NUMPAD_MULTIPLY</c>.</summary>
        internal const int AndroidKeyNumpadMultiply = 155;

        /// <summary>The LED board baud rate.</summary>
        internal const int LedBaudRate = 115200;
        /// <summary>The node address of the LED board.</summary>
        internal const int LedNode = 17;
        /// <summary>The first LED index of the ring.</summary>
        internal const int LedBase = 0;
        /// <summary>The address of the host, the destination of every reply.</summary>
        internal const int LedHostAddress = 1;
        /// <summary>The byte that starts every LED frame.</summary>
        internal const byte LedSync = 0xE0;
        /// <summary>The byte that escapes a sync or escape byte; the escaped byte follows decremented by one.</summary>
        internal const byte LedEscape = 0xD0;
        /// <summary>The command that sets one indexed LED to an RGB color.</summary>
        internal const int LedSetColorCommand = 0x31;
        /// <summary>The command that sets the cabinet (FET) light brightness.</summary>
        internal const int LedCabinetCommand = 0x39;
        /// <summary>The command that latches the colors written since the previous commit.</summary>
        internal const int LedCommitCommand = 0x3C;
        /// <summary>The command that enables replies; the board does not acknowledge it.</summary>
        internal const int LedEnableRepliesCommand = 0x7D;
        /// <summary>The command that queries the board information.</summary>
        internal const int LedBoardInfoCommand = 0xF0;
        /// <summary>The reply status of an accepted command.</summary>
        internal const int LedStatusOk = 1;
        /// <summary>The reply report of an accepted command.</summary>
        internal const int LedReportOk = 1;
        /// <summary>The longest command payload.</summary>
        internal const int LedMaxPayloadLength = 254;
        /// <summary>The longest encoded command: the sync byte, then every body and checksum byte escaped.</summary>
        internal const int LedMaxEncodedLength = 1 + (2 * (4 + LedMaxPayloadLength + 1));
        /// <summary>The highest LED index.</summary>
        internal const int LedMaxIndex = 31;
        /// <summary>The length of a <see cref="LedSetColorCommand"/> payload: the index and the RGB channels.</summary>
        internal const int LedColorPayloadLength = 4;
        /// <summary>The length of a <see cref="LedCabinetCommand"/> payload.</summary>
        internal const int LedCabinetPayloadLength = 3;
        /// <summary>The number of ring lamps.</summary>
        internal const int RingLampCount = 8;
        /// <summary>The number of colors in a lighting frame: the ring lamps and the cabinet light.</summary>
        internal const int LightingFrameLength = RingLampCount + 1;
        /// <summary>The board identity the <see cref="LedBoardInfoCommand"/> reply must start with.</summary>
        internal const string LedBoardIdentity = "15070-04";

        /// <summary>The length of the IO4 ceiling light output report, including the report ID.</summary>
        internal const int CeilingReportLength = 64;
        /// <summary>The report ID of the IO4 ceiling light output report.</summary>
        internal const byte CeilingReportId = 0x10;

        /// <summary>Gets the command that restarts the touch stream, <c>{HALT}{RSET}{STAT}</c>.</summary>
        internal static ReadOnlySpan<byte> TouchStartCommand => new byte[]
        {
            (byte)'{', (byte)'H', (byte)'A', (byte)'L', (byte)'T', (byte)'}',
            (byte)'{', (byte)'R', (byte)'S', (byte)'E', (byte)'T', (byte)'}',
            (byte)'{', (byte)'S', (byte)'T', (byte)'A', (byte)'T', (byte)'}',
        };

        /// <summary>Gets the command that stops the touch stream, <c>{HALT}</c>.</summary>
        internal static ReadOnlySpan<byte> TouchStopCommand => new byte[]
        {
            (byte)'{', (byte)'H', (byte)'A', (byte)'L', (byte)'T', (byte)'}',
        };

        /// <summary>Gets the bank word bits of A1 to A8; they are active low.</summary>
        private static ReadOnlySpan<byte> Io4RingBits => new byte[] { 2, 3, 0, 15, 14, 13, 12, 11 };

        /// <summary>
        /// Gets the HID keyboard usages of the first-player key map, firmware <c>BUTTON_NKRO_MAP_P1</c>: W, E, D, C, X,
        /// Z, A, Q for A1 to A8, then 3 (Test), F1 (Service), F2 (Select) and F3 (Coin).
        /// </summary>
        internal static ReadOnlySpan<byte> Key1Usages => new byte[]
        {
            0x1A, 0x08, 0x07, 0x06, 0x1B, 0x1D, 0x04, 0x14, 0x20, 0x3A, 0x3B, 0x3C,
        };

        /// <summary>
        /// Gets the HID keyboard usages of the second-player key map, firmware <c>BUTTON_NKRO_MAP_P2</c>: keypad 8, 9,
        /// 6, 3, 2, 1, 4, 7 for A1 to A8, then keypad * (Test), F1 (Service), F2 (Select) and F3 (Coin).
        /// </summary>
        internal static ReadOnlySpan<byte> Key2Usages => new byte[]
        {
            0x60, 0x61, 0x5E, 0x5B, 0x5A, 0x59, 0x5C, 0x5F, 0x55, 0x3A, 0x3B, 0x3C,
        };

        /// <summary>
        /// Gets the managed button slot of each key map position: A1 to A8, Test, Service and P1 for the Select switch;
        /// the coin switch has no game button and is -1.
        /// </summary>
        internal static ReadOnlySpan<sbyte> KeyMapSlots => new sbyte[]
        {
            0, 1, 2, 3, 4, 5, 6, 7, TestButtonSlot, ServiceButtonSlot, P1ButtonSlot, -1,
        };

        /// <summary>
        /// Returns the Android key code that Android's generic key layout assigns to a HID keyboard usage, for the
        /// letters, digits, function keys and keypad keys the controller key maps use.
        /// </summary>
        /// <param name="usage">The HID keyboard page usage.</param>
        /// <returns>The Android key code, or -1 for a usage outside those groups.</returns>
        internal static int AndroidKeyCodeOfUsage(int usage)
        {
            if (usage >= 0x04 && usage <= 0x1D)
            {
                // KEYCODE_A to KEYCODE_Z.
                return 29 + (usage - 0x04);
            }
            if (usage >= 0x1E && usage <= 0x26)
            {
                // KEYCODE_1 to KEYCODE_9.
                return 8 + (usage - 0x1E);
            }
            if (usage >= 0x3A && usage <= 0x45)
            {
                // KEYCODE_F1 to KEYCODE_F12.
                return 131 + (usage - 0x3A);
            }
            if (usage >= 0x59 && usage <= 0x61)
            {
                // KEYCODE_NUMPAD_1 to KEYCODE_NUMPAD_9.
                return 145 + (usage - 0x59);
            }
            return usage switch
            {
                0x27 => 7,
                0x55 => AndroidKeyNumpadMultiply,
                0x62 => 144,
                _ => -1,
            };
        }

        /// <summary>
        /// Decodes the buttons of one SEGA IO4 input report: ID <see cref="Io4ReportId"/> with a 63-byte payload whose
        /// button banks begin at payload offset 28. The ring buttons are active low in the little-endian word of the
        /// bank; P1 is the active-high function switch in payload byte 28, bit 1, independent of the bank, as
        /// MajdataPlay's GeneralHIDDevice reads it. Test (word bit 9) and Service (word bit 6) are active high in the
        /// bank word, as the firmware's <c>native_to_io4</c> sets them.
        /// </summary>
        /// <param name="report">The input report, including the report ID.</param>
        /// <param name="bank">The button bank, 0 for player 1.</param>
        /// <param name="buttons">
        /// Receives A1 to A8 in bits 0 to 7, P1 in bit <see cref="Io4P1Bit"/>, Test in bit <see cref="Io4TestBit"/> and
        /// Service in bit <see cref="Io4ServiceBit"/>; zero when malformed.
        /// </param>
        /// <returns>True when decoded; false when the report has another length or ID, which callers treat as an input failure.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="bank"/> is not 0 or 1.</exception>
        internal static bool TryDecodeIo4(ReadOnlySpan<byte> report, int bank, out int buttons)
        {
            if (bank < 0 || bank >= Io4BankCount)
            {
                throw new ArgumentOutOfRangeException(nameof(bank), bank, "The IO4 bank must be 0 or 1.");
            }
            buttons = 0;
            if (report.Length != Io4ReportLength || report[0] != Io4ReportId)
            {
                return false;
            }
            var offset = Io4ButtonWordOffset + (bank * 2);
            var word = report[offset] | (report[offset + 1] << 8);
            var ringBits = Io4RingBits;
            for (var i = 0; i < Io4RingButtonCount; i++)
            {
                if ((word & (1 << ringBits[i])) == 0)
                {
                    buttons |= 1 << i;
                }
            }
            if ((report[Io4FunctionByteOffset] & Io4P1Mask) != 0)
            {
                buttons |= 1 << Io4P1Bit;
            }
            if ((word & (1 << Io4TestWordBit)) != 0)
            {
                buttons |= 1 << Io4TestBit;
            }
            if ((word & (1 << Io4ServiceWordBit)) != 0)
            {
                buttons |= 1 << Io4ServiceBit;
            }
            return true;

        }

        /// <summary>
        /// Encodes one LED board command: the sync byte, then the destination, the host address, the payload length
        /// plus one, the command, the payload and the additive checksum of those bytes. A sync or escape byte in the
        /// body or checksum is written as the escape byte followed by the byte minus one.
        /// </summary>
        /// <param name="destination">The node address, 1 to 255.</param>
        /// <param name="command">The command byte.</param>
        /// <param name="payload">The payload, at most <see cref="LedMaxPayloadLength"/> bytes.</param>
        /// <param name="packet">Receives the encoded command, at least <see cref="LedMaxEncodedLength"/> bytes suffice.</param>
        /// <returns>The number of bytes written.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="destination"/> or the payload length is out of range, or <paramref name="packet"/> is too short.
        /// </exception>
        internal static int EncodeLedCommand(int destination, int command, ReadOnlySpan<byte> payload, Span<byte> packet)
        {
            if (destination < 1 || destination > 255)
            {
                throw new ArgumentOutOfRangeException(nameof(destination), destination, "The LED node must be 1 to 255.");
            }
            if (payload.Length > LedMaxPayloadLength)
            {
                throw new ArgumentOutOfRangeException(nameof(payload), payload.Length, "The LED payload is too long.");
            }
            Span<byte> header = stackalloc byte[4];
            header[0] = (byte)destination;
            header[1] = LedHostAddress;
            header[2] = (byte)(payload.Length + 1);
            header[3] = (byte)command;
            return EncodeFrame(header, payload, packet);
        }

        /// <summary>Encodes one LED board command into a new array, see <see cref="EncodeLedCommand(int, int, ReadOnlySpan{byte}, Span{byte})"/>.</summary>
        /// <param name="destination">The node address, 1 to 255.</param>
        /// <param name="command">The command byte.</param>
        /// <param name="payload">The payload, at most <see cref="LedMaxPayloadLength"/> bytes.</param>
        /// <returns>The encoded command.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="destination"/> or the payload length is out of range.</exception>
        internal static byte[] EncodeLedCommand(int destination, int command, ReadOnlySpan<byte> payload)
        {
            Span<byte> packet = stackalloc byte[LedMaxEncodedLength];
            var length = EncodeLedCommand(destination, command, payload, packet);
            return packet.Slice(0, length).ToArray();
        }

        /// <summary>
        /// Encodes one LED board reply as the board sends it: the sync byte, then the host address, the source node,
        /// the payload length plus three, the status, the command, the report, the payload and the additive checksum,
        /// escaped like a command. Used for the exact acknowledgements of fixed commands.
        /// </summary>
        /// <param name="source">The replying node address.</param>
        /// <param name="command">The acknowledged command.</param>
        /// <param name="status">The reply status, <see cref="LedStatusOk"/> for an accepted command.</param>
        /// <param name="report">The reply report, <see cref="LedReportOk"/> for an accepted command.</param>
        /// <param name="payload">The reply payload, at most 252 bytes.</param>
        /// <returns>The encoded reply.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The payload is longer than 252 bytes.</exception>
        internal static byte[] EncodeLedReply(int source, int command, int status, int report, ReadOnlySpan<byte> payload)
        {
            Span<byte> packet = stackalloc byte[LedMaxEncodedLength];
            var length = EncodeLedReply(source, command, status, report, payload, packet);
            return packet.Slice(0, length).ToArray();
        }

        /// <summary>
        /// Encodes one LED board reply as the board sends it into a buffer, without allocating; see
        /// <see cref="EncodeLedReply(int, int, int, int, ReadOnlySpan{byte})"/>.
        /// </summary>
        /// <param name="source">The replying node address.</param>
        /// <param name="command">The acknowledged command.</param>
        /// <param name="status">The reply status, <see cref="LedStatusOk"/> for an accepted command.</param>
        /// <param name="report">The reply report, <see cref="LedReportOk"/> for an accepted command.</param>
        /// <param name="payload">The reply payload, at most 252 bytes.</param>
        /// <param name="destination">Receives the encoded reply; <see cref="LedMaxEncodedLength"/> bytes always suffice.</param>
        /// <returns>The number of bytes written.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The payload is longer than 252 bytes, or <paramref name="destination"/> is too short.</exception>
        internal static int EncodeLedReply(int source, int command, int status, int report, ReadOnlySpan<byte> payload,
                                           Span<byte> destination)
        {
            if (payload.Length > LedMaxPayloadLength - 2)
            {
                throw new ArgumentOutOfRangeException(nameof(payload), payload.Length, "The LED reply payload is too long.");
            }
            Span<byte> header = stackalloc byte[6];
            header[0] = LedHostAddress;
            header[1] = (byte)source;
            header[2] = (byte)(payload.Length + 3);
            header[3] = (byte)status;
            header[4] = (byte)command;
            header[5] = (byte)report;
            return EncodeFrame(header, payload, destination);
        }

        /// <summary>Writes the payload of a <see cref="LedSetColorCommand"/>.</summary>
        /// <param name="index">The LED index, 0 to <see cref="LedMaxIndex"/>.</param>
        /// <param name="rgb">The packed <c>0xRRGGBB</c> color; higher bits are ignored.</param>
        /// <param name="payload">Receives <see cref="LedColorPayloadLength"/> bytes.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is out of range or <paramref name="payload"/> is too short.</exception>
        internal static void EncodeLedColor(int index, int rgb, Span<byte> payload)
        {
            if (index < 0 || index > LedMaxIndex)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "The LED index must be 0 to 31.");
            }
            if (payload.Length < LedColorPayloadLength)
            {
                throw new ArgumentOutOfRangeException(nameof(payload), payload.Length, "The color payload needs four bytes.");
            }
            payload[0] = (byte)index;
            payload[1] = (byte)(rgb >> 16);
            payload[2] = (byte)(rgb >> 8);
            payload[3] = (byte)rgb;
        }

        /// <summary>Returns whether a <see cref="LedBoardInfoCommand"/> reply identifies a BD15070-04 board.</summary>
        /// <param name="payload">The reply payload.</param>
        /// <returns>True when the payload starts with the ASCII <see cref="LedBoardIdentity"/>.</returns>
        internal static bool IsLedBoardIdentity(ReadOnlySpan<byte> payload)
        {
            if (payload.Length < LedBoardIdentity.Length)
            {
                return false;
            }
            for (var i = 0; i < LedBoardIdentity.Length; i++)
            {
                if (payload[i] != LedBoardIdentity[i])
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Scales every channel of a color by a brightness, rounding to the nearest value.</summary>
        /// <param name="rgb">The packed <c>0xRRGGBB</c> color; higher bits are ignored.</param>
        /// <param name="percent">The brightness in percent, clamped to 0 to 100.</param>
        /// <returns>The scaled packed color.</returns>
        internal static int ScaleColor(int rgb, int percent)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            var r = ((((rgb >> 16) & 255) * percent) + 50) / 100;
            var g = ((((rgb >> 8) & 255) * percent) + 50) / 100;
            var b = (((rgb & 255) * percent) + 50) / 100;
            return (r << 16) | (g << 8) | b;
        }

        /// <summary>
        /// Converts a game lighting frame to the physical lamps: game lamp <c>i</c> lights physical lamp
        /// <c>rotation + i</c> (or <c>rotation - i</c> when reversed) modulo 8, every color is scaled by the brightness, and the cabinet entry becomes the
        /// brightest channel of the scaled cabinet color, the FET level.
        /// </summary>
        /// <param name="colors">The game frame: eight ring colors, then the cabinet color.</param>
        /// <param name="brightness">The brightness in percent, clamped to 0 to 100.</param>
        /// <param name="rotation">The physical lamp of game lamp 0, taken modulo 8.</param>
        /// <param name="reverse">Whether the game lamps run against the physical order.</param>
        /// <param name="physical">Receives eight physical lamp colors, then the cabinet FET level.</param>
        /// <exception cref="ArgumentException">A span does not hold <see cref="LightingFrameLength"/> entries.</exception>
        internal static void MapRingFrame(ReadOnlySpan<int> colors, int brightness, int rotation, bool reverse, Span<int> physical)
        {
            if (colors.Length != LightingFrameLength || physical.Length != LightingFrameLength)
            {
                throw new ArgumentException("A lighting frame holds eight ring colors and the cabinet light.");
            }
            rotation = ((rotation % RingLampCount) + RingLampCount) % RingLampCount;
            for (var i = 0; i < RingLampCount; i++)
            {
                var lamp = rotation + (reverse ? -i : i);
                lamp = ((lamp % RingLampCount) + RingLampCount) % RingLampCount;
                physical[lamp] = ScaleColor(colors[i], brightness);
            }
            var cabinet = ScaleColor(colors[RingLampCount], brightness);
            physical[RingLampCount] = Math.Max((cabinet >> 16) & 255, Math.Max((cabinet >> 8) & 255, cabinet & 255));
        }

        /// <summary>
        /// Mixes the ceiling light color: the rounded per-channel mean of the eight ring lamps. MajdataPlay has no
        /// separate RGB ceiling channel, and the cabinet brightness stays the independent white FET output.
        /// </summary>
        /// <param name="colors">The game frame: eight ring colors, then the cabinet color, which is ignored.</param>
        /// <returns>The packed <c>0xRRGGBB</c> ceiling color.</returns>
        /// <exception cref="ArgumentException"><paramref name="colors"/> does not hold <see cref="LightingFrameLength"/> entries.</exception>
        internal static int CeilingColor(ReadOnlySpan<int> colors)
        {
            if (colors.Length != LightingFrameLength)
            {
                throw new ArgumentException("A lighting frame holds eight ring colors and the cabinet light.", nameof(colors));
            }
            var r = 0;
            var g = 0;
            var b = 0;
            for (var i = 0; i < RingLampCount; i++)
            {
                r += (colors[i] >> 16) & 255;
                g += (colors[i] >> 8) & 255;
                b += colors[i] & 255;
            }
            return (((r + 4) / 8) << 16) | (((g + 4) / 8) << 8) | ((b + 4) / 8);
        }

        /// <summary>
        /// Encodes the IO4 ceiling light output report, following whowechina/mai_pico firmware/src/hid.c: report ID
        /// <see cref="CeilingReportId"/>, then <c>41 FC 00</c>, then each RGB channel twice, once per player channel, so
        /// the controller selects its player; the remaining bytes are zero. No CDC escaping applies.
        /// </summary>
        /// <param name="rgb">The packed <c>0xRRGGBB</c> color; higher bits are ignored.</param>
        /// <param name="report">Receives the report, exactly <see cref="CeilingReportLength"/> bytes.</param>
        /// <exception cref="ArgumentException"><paramref name="report"/> is not <see cref="CeilingReportLength"/> bytes long.</exception>
        internal static void EncodeCeilingReport(int rgb, Span<byte> report)
        {
            if (report.Length != CeilingReportLength)
            {
                throw new ArgumentException("The IO4 ceiling report is 64 bytes long.", nameof(report));
            }
            report.Clear();
            report[0] = CeilingReportId;
            report[1] = 0x41;
            report[2] = 0xFC;
            report[4] = (byte)(rgb >> 16);
            report[5] = (byte)(rgb >> 16);
            report[6] = (byte)(rgb >> 8);
            report[7] = (byte)(rgb >> 8);
            report[8] = (byte)rgb;
            report[9] = (byte)rgb;
        }

        /// <summary>
        /// Creates the fixed terminal blackout of the ring: every ring lamp black, the commit, and a zero cabinet level
        /// when the cabinet light may be lit. Each step carries the complete acknowledgement the board sends on success,
        /// so a teardown that runs without the managed parser can still confirm delivery.
        /// </summary>
        /// <param name="node">The LED board node address.</param>
        /// <param name="ledBase">The first LED index of the ring, 0 to 24.</param>
        /// <param name="cabinet">Whether the cabinet light is controlled and must be switched off too.</param>
        /// <returns>The ordered steps.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> or <paramref name="ledBase"/> is out of range.</exception>
        internal static IReadOnlyList<GeneralLedTerminalStep> CreateTerminalBlackout(int node, int ledBase, bool cabinet)
        {
            if (ledBase < 0 || ledBase + RingLampCount - 1 > LedMaxIndex)
            {
                throw new ArgumentOutOfRangeException(nameof(ledBase), ledBase, "The ring LED base must be 0 to 24.");
            }
            var steps = new List<GeneralLedTerminalStep>(RingLampCount + 2);
            Span<byte> color = stackalloc byte[LedColorPayloadLength];
            for (var i = 0; i < RingLampCount; i++)
            {
                EncodeLedColor(ledBase + i, 0, color);
                steps.Add(CreateTerminalStep(node, LedSetColorCommand, color));
            }
            steps.Add(CreateTerminalStep(node, LedCommitCommand, ReadOnlySpan<byte>.Empty));
            if (cabinet)
            {
                Span<byte> dark = stackalloc byte[LedCabinetPayloadLength];
                steps.Add(CreateTerminalStep(node, LedCabinetCommand, dark));
            }
            return steps;
        }

        /// <summary>Creates one terminal step with its expected acknowledgement.</summary>
        /// <param name="node">The LED board node address.</param>
        /// <param name="command">The command byte.</param>
        /// <param name="payload">The command payload.</param>
        /// <returns>The step.</returns>
        private static GeneralLedTerminalStep CreateTerminalStep(int node, int command, ReadOnlySpan<byte> payload)
        {
            return new GeneralLedTerminalStep(command, EncodeLedCommand(node, command, payload),
                EncodeLedReply(node, command, LedStatusOk, LedReportOk, ReadOnlySpan<byte>.Empty));
        }

        /// <summary>Writes the sync byte, the escaped header and payload, and the escaped checksum.</summary>
        /// <param name="header">The frame header bytes.</param>
        /// <param name="payload">The payload bytes.</param>
        /// <param name="packet">Receives the frame.</param>
        /// <returns>The number of bytes written.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="packet"/> is too short.</exception>
        private static int EncodeFrame(ReadOnlySpan<byte> header, ReadOnlySpan<byte> payload, Span<byte> packet)
        {
            if (packet.Length < 1 + (2 * (header.Length + payload.Length + 1)))
            {
                throw new ArgumentOutOfRangeException(nameof(packet), packet.Length, "The LED packet buffer is too short.");
            }
            var length = 0;
            packet[length++] = LedSync;
            var sum = 0;
            foreach (var value in header)
            {
                sum = (sum + value) & 255;
                length = WriteEscaped(packet, length, value);
            }
            foreach (var value in payload)
            {
                sum = (sum + value) & 255;
                length = WriteEscaped(packet, length, value);
            }
            return WriteEscaped(packet, length, (byte)sum);
        }

        /// <summary>Writes one byte, escaping a sync or escape byte.</summary>
        /// <param name="packet">The packet.</param>
        /// <param name="length">The current length.</param>
        /// <param name="value">The byte.</param>
        /// <returns>The new length.</returns>
        private static int WriteEscaped(Span<byte> packet, int length, byte value)
        {
            if (value == LedSync || value == LedEscape)
            {
                packet[length++] = LedEscape;
                value = (byte)(value - 1);
            }
            packet[length++] = value;
            return length;
        }
    }

    /// <summary>One fixed command of the terminal ring blackout and the acknowledgement that confirms it.</summary>
    internal sealed class GeneralLedTerminalStep
    {
        /// <summary>Creates a step.</summary>
        /// <param name="command">The command byte.</param>
        /// <param name="packet">The encoded command.</param>
        /// <param name="expectedReply">The encoded acknowledgement of a successful command.</param>
        internal GeneralLedTerminalStep(int command, byte[] packet, byte[] expectedReply)
        {
            Command = command;
            Packet = packet;
            ExpectedReply = expectedReply;
        }

        /// <summary>Gets the command byte.</summary>
        internal int Command { get; }
        /// <summary>Gets the encoded command.</summary>
        internal byte[] Packet { get; }
        /// <summary>Gets the complete encoded acknowledgement of a successful command.</summary>
        internal byte[] ExpectedReply { get; }
    }

    /// <summary>
    /// Frames the General serial touch stream across arbitrary chunk boundaries: <c>(</c> restarts framing, exactly seven
    /// body bytes of 0 to 31 carry five sensor bits each, and <c>)</c> commits the 34 physical sensors. Any other byte
    /// inside a frame, or an eighth body byte, abandons the frame until the next <c>(</c>.
    /// </summary>
    internal sealed class GeneralTouchStreamParser
    {
        /// <summary>The body bytes of the frame being read.</summary>
        private readonly byte[] _body = new byte[GeneralProtocol.TouchBodyLength];
        /// <summary>The number of body bytes read, or -1 outside a frame.</summary>
        private int _size = -1;

        /// <summary>Gets whether a frame was started and not yet committed or abandoned.</summary>
        internal bool InFrame => _size >= 0;

        /// <summary>Discards a partial frame, for example after bytes of the stream were lost.</summary>
        internal void Reset()
        {
            _size = -1;
        }

        /// <summary>
        /// Consumes bytes up to and including the next committed frame. Call repeatedly until it returns false to read
        /// every frame of a chunk in order.
        /// </summary>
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
                if (value == GeneralProtocol.TouchFrameStart)
                {
                    _size = 0;
                    continue;
                }
                if (value == GeneralProtocol.TouchFrameEnd)
                {
                    var complete = _size == GeneralProtocol.TouchBodyLength;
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
                if (_size < GeneralProtocol.TouchBodyLength && value <= GeneralProtocol.TouchMaxBodyValue)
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
            for (var i = 0; i < GeneralProtocol.TouchSensorCount; i++)
            {
                var value = _body[i / GeneralProtocol.TouchBitsPerByte];
                if ((value & (1 << (i % GeneralProtocol.TouchBitsPerByte))) != 0)
                {
                    sensors |= 1L << i;
                }
            }
            return sensors;
        }
    }

    /// <summary>One validated LED board reply; its payload stays in the parser until the next read.</summary>
    internal readonly struct GeneralLedReply
    {
        /// <summary>Creates a reply.</summary>
        /// <param name="source">The replying node address.</param>
        /// <param name="command">The acknowledged command.</param>
        /// <param name="status">The reply status.</param>
        /// <param name="report">The reply report.</param>
        internal GeneralLedReply(int source, int command, int status, int report)
        {
            Source = source;
            Command = command;
            Status = status;
            Report = report;
        }

        /// <summary>Gets the replying node address.</summary>
        internal int Source { get; }
        /// <summary>Gets the acknowledged command.</summary>
        internal int Command { get; }
        /// <summary>Gets the reply status.</summary>
        internal int Status { get; }
        /// <summary>Gets the reply report.</summary>
        internal int Report { get; }
        /// <summary>Gets whether the board accepted the command: status and report are both one.</summary>
        internal bool IsSuccess => Status == GeneralProtocol.LedStatusOk && Report == GeneralProtocol.LedReportOk;
    }

    /// <summary>
    /// Parses LED board replies across arbitrary chunk boundaries. An unescaped sync byte restarts a frame; a frame is
    /// complete when its length byte is satisfied, and is reported only when it is addressed to the host, holds at
    /// least the status, command and report, and its additive checksum matches. Matching the source node and the
    /// expected command is left to the caller.
    /// </summary>
    internal sealed class GeneralLedReplyParser
    {
        /// <summary>The unescaped bytes of the frame being read, after the sync byte.</summary>
        private readonly byte[] _buffer = new byte[260];
        /// <summary>The number of bytes in <see cref="_buffer"/>.</summary>
        private int _length;
        /// <summary>The payload length of the latest reply.</summary>
        private int _payloadLength;
        /// <summary>Whether a frame is being read.</summary>
        private bool _active;
        /// <summary>Whether the previous byte was the escape byte.</summary>
        private bool _escape;

        /// <summary>Gets the payload of the reply returned by the latest successful <see cref="TryRead"/>.</summary>
        internal ReadOnlySpan<byte> Payload => _buffer.AsSpan(6, _payloadLength);

        /// <summary>Discards a partial frame, for example after the handle was replaced.</summary>
        internal void Reset()
        {
            _active = false;
            _escape = false;
            _length = 0;
            _payloadLength = 0;
        }

        /// <summary>
        /// Consumes bytes up to and including the next valid reply. Call repeatedly until it returns false to read every
        /// reply of a chunk in order.
        /// </summary>
        /// <param name="chunk">The unread bytes; advanced past the consumed bytes.</param>
        /// <param name="reply">Receives the reply; its payload is <see cref="Payload"/>.</param>
        /// <returns>True when a valid reply was read; false when the chunk is exhausted.</returns>
        internal bool TryRead(ref ReadOnlySpan<byte> chunk, out GeneralLedReply reply)
        {
            reply = default;
            while (chunk.Length > 0)
            {
                var value = (int)chunk[0];
                chunk = chunk.Slice(1);
                if (!_escape && value == GeneralProtocol.LedSync)
                {
                    _active = true;
                    _length = 0;
                    continue;
                }
                if (!_active)
                {
                    continue;
                }
                if (!_escape && value == GeneralProtocol.LedEscape)
                {
                    _escape = true;
                    continue;
                }
                if (_escape)
                {
                    value = (value + 1) & 255;
                }
                _escape = false;
                if (_length >= _buffer.Length)
                {
                    _active = false;
                    continue;
                }
                _buffer[_length++] = (byte)value;
                if (_length < 3 || _length != _buffer[2] + 4)
                {
                    continue;
                }
                _active = false;
                var sum = 0;
                for (var i = 0; i < _length - 1; i++)
                {
                    sum = (sum + _buffer[i]) & 255;
                }
                if (_length >= 7 && sum == _buffer[_length - 1] && _buffer[0] == GeneralProtocol.LedHostAddress)
                {
                    _payloadLength = _length - 7;
                    reply = new GeneralLedReply(_buffer[1], _buffer[4], _buffer[3], _buffer[5]);
                    return true;
                }
            }
            return false;
        }
    }
}
