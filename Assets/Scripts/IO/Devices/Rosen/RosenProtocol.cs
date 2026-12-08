#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace MajdataPlay.IO
{
    /// <summary>
    /// The wire formats of Rosen controllers, such as onii-mai and mai_pico: the serial touch sensor stream, the SEGA
    /// IO4 input report, the Mai2LED / BD15070-04 lighting board frames, the IO4 ceiling (banner) light output report and
    /// the controller keyboard maps. No vendor code is bundled; the formats follow whowechina/mai_pico
    /// <c>firmware/src</c> (<c>hid.c</c>, <c>io.c</c>, <c>usb_descriptors.c</c>, <c>board_defs.h</c>) and are
    /// corroborated by onii.cc and Sucareto/Mai2Touch. The codecs take spans and integers only, so the desktop HID and
    /// serial devices (<c>RosenButtonRingDevice</c>, <c>RosenTouchPanelDevice</c> and <c>RosenLedDevice</c>), the
    /// Android USB profile and the standalone validation harness share them. Where
    /// the desktop devices have always differed on the wire, an explicit parameter selects their exact behavior.
    /// </summary>
    internal static class RosenProtocol
    {
        /// <summary>The number of physical touch sensors in a touch frame: A1 to A8, B1 to B8, C1, C2, D1 to D8 and E1 to E8.</summary>
        internal const int TouchSensorCount = 34;
        /// <summary>The mask of every physical touch sensor bit.</summary>
        internal const long TouchSensorMask = (1L << TouchSensorCount) - 1;
        /// <summary>
        /// The number of touch slots a frame body carries, five bits in each of the seven body bytes: the physical
        /// sensors, then the unused fifth bit of the last body byte, which the desktop touch panel publishes too.
        /// </summary>
        internal const int TouchSlotCount = TouchBodyLength * TouchBitsPerByte;
        /// <summary>The length of a touch frame: the start byte, the body and the end byte.</summary>
        internal const int TouchFrameLength = TouchBodyLength + 2;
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
        /// <summary>The touch command that resets the panel.</summary>
        internal const string TouchResetCommand = "{RSET}";
        /// <summary>The touch command that stops the touch stream.</summary>
        internal const string TouchHaltCommand = "{HALT}";
        /// <summary>The touch command that starts the touch stream.</summary>
        internal const string TouchStatCommand = "{STAT}";
        /// <summary>The sensor code of A1 in the ratio and sensitivity commands, <c>A</c>.</summary>
        internal const byte TouchFirstSensorCode = 0x41;
        /// <summary>The sensor code of E8 in the ratio and sensitivity commands, <c>b</c>.</summary>
        internal const byte TouchLastSensorCode = 0x62;
        /// <summary>The sensor code of A8, the last code of the A group.</summary>
        private const byte TouchLastAreaACode = 0x48;
        /// <summary>The sensor code of B8, the last code of the B group.</summary>
        private const byte TouchLastAreaBCode = 0x50;
        /// <summary>The sensor code of C2, the last code of the C group.</summary>
        private const byte TouchLastAreaCCode = 0x52;
        /// <summary>The sensor code of D8, the last code of the D group; E1 to E8 follow it.</summary>
        private const byte TouchLastAreaDCode = 0x5A;
        /// <summary>The sensitivity value of the A group at the default level, also used for an unknown sensor code.</summary>
        private const byte TouchDefaultAreaASensitivity = 0x28;
        /// <summary>The sensitivity value of the B, C, D and E groups at the default level.</summary>
        private const byte TouchDefaultAreaBcdeSensitivity = 0x14;

        /// <summary>The length of an IO4 input report, including the report ID.</summary>
        internal const int Io4ReportLength = 64;
        /// <summary>The report ID of an IO4 input report.</summary>
        internal const byte Io4ReportId = 1;
        /// <summary>The report offset of the little-endian button word of bank 0; bank 1 follows it.</summary>
        internal const int Io4ButtonWordOffset = 29;
        /// <summary>The active-high bit of the P1 select switch in the bank 0 word, read from bank 0 for either bank.</summary>
        internal const int Io4SelectWordBit = 1;
        /// <summary>The report offset of the byte whose bit 0 the desktop button ring publishes as the Service switch.</summary>
        internal const int Io4ServiceByteOffset = 26;
        /// <summary>The active-high mask of the desktop Service switch in <see cref="Io4ServiceByteOffset"/>.</summary>
        internal const int Io4ServiceByteMask = 1;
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
        /// <summary>
        /// The active-high bit 6 of the bank word: the firmware's Service switch, which the Android profile reads, and the
        /// bit the desktop button ring has always published as the P2 select switch.
        /// </summary>
        internal const int Io4ServiceWordBit = 6;
        /// <summary>The number of managed button slots: A1 to A8, Test, P1, Service and P2, the <see cref="ButtonZone"/> values.</summary>
        internal const int ButtonSlotCount = 12;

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
        /// <summary>The managed button slot of the P2 select switch, <see cref="ButtonZone.P2"/>.</summary>
        internal const int P2ButtonSlot = (int)ButtonZone.P2;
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
        /// <summary>The length of an unescaped <see cref="LedSetColorCommand"/>: the sync byte, header, payload and checksum.</summary>
        internal const int LedUnescapedColorCommandLength = 1 + 4 + LedColorPayloadLength + 1;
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

        /// <summary>The ASCII bytes of <see cref="TouchStartCommand"/>.</summary>
        private static readonly byte[] TouchStartBytes =
            Encoding.ASCII.GetBytes(TouchHaltCommand + TouchResetCommand + TouchStatCommand);

        /// <summary>The ASCII bytes of <see cref="TouchStopCommand"/>.</summary>
        private static readonly byte[] TouchStopBytes = Encoding.ASCII.GetBytes(TouchHaltCommand);

        /// <summary>Gets the command that restarts the touch stream, <c>{HALT}{RSET}{STAT}</c>.</summary>
        internal static ReadOnlySpan<byte> TouchStartCommand => TouchStartBytes;

        /// <summary>Gets the command that stops the touch stream, <c>{HALT}</c>.</summary>
        internal static ReadOnlySpan<byte> TouchStopCommand => TouchStopBytes;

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

        /// <summary>Returns the panel side the ratio and sensitivity commands address: <c>L</c> for player 1, otherwise <c>R</c>.</summary>
        /// <param name="player">The player index.</param>
        /// <returns>The side character.</returns>
        internal static char TouchPanelSide(int player)
        {
            return player == 1 ? 'L' : 'R';
        }

        /// <summary>Formats the touch command that sets the ratio of one sensor to 2, <c>{side sensor r2}</c>.</summary>
        /// <param name="side">The panel side, see <see cref="TouchPanelSide"/>.</param>
        /// <param name="sensor">The sensor code, <see cref="TouchFirstSensorCode"/> to <see cref="TouchLastSensorCode"/>.</param>
        /// <returns>The command text; every character is ASCII.</returns>
        internal static string FormatTouchRatioCommand(char side, byte sensor)
        {
            return $"{{{side}{(char)sensor}r2}}";
        }

        /// <summary>Formats the touch command that overrides the sensitivity of one sensor, <c>{side sensor k value}</c>.</summary>
        /// <param name="side">The panel side, see <see cref="TouchPanelSide"/>.</param>
        /// <param name="sensor">The sensor code, <see cref="TouchFirstSensorCode"/> to <see cref="TouchLastSensorCode"/>.</param>
        /// <param name="value">The sensitivity value, see <see cref="GetTouchSensitivityValue"/>.</param>
        /// <returns>The command text; every character is ASCII.</returns>
        internal static string FormatTouchSensitivityCommand(char side, byte sensor, byte value)
        {
            return $"{{{side}{(char)sensor}k{(char)value}}}";
        }

        /// <summary>
        /// Returns the sensitivity value of one sensor for the configured levels, following Sucareto/Mai2Touch: a lower
        /// value is more sensitive, and A1 to A8 use their own table. A level outside -5 to 5 is the default level 0.
        /// </summary>
        /// <param name="sensor">The sensor code, <see cref="TouchFirstSensorCode"/> to <see cref="TouchLastSensorCode"/>.</param>
        /// <param name="levels">The levels of the A, B, C, D and E groups, -5 to 5.</param>
        /// <returns>The sensitivity value; the default A value for an unknown sensor code.</returns>
        internal static byte GetTouchSensitivityValue(byte sensor, (int A, int B, int C, int D, int E) levels)
        {
            if (sensor < TouchFirstSensorCode || sensor > TouchLastSensorCode)
            {
                return TouchDefaultAreaASensitivity;
            }
            if (sensor <= TouchLastAreaACode)
            {
                return levels.A switch
                {
                    -5 => 0x5A,
                    -4 => 0x50,
                    -3 => 0x46,
                    -2 => 0x3C,
                    -1 => 0x32,
                    1 => 0x1E,
                    2 => 0x1A,
                    3 => 0x17,
                    4 => 0x14,
                    5 => 0x0A,
                    _ => TouchDefaultAreaASensitivity,
                };
            }
            var level = levels.E;
            if (sensor <= TouchLastAreaBCode)
            {
                level = levels.B;
            }
            else if (sensor <= TouchLastAreaCCode)
            {
                level = levels.C;
            }
            else if (sensor <= TouchLastAreaDCode)
            {
                level = levels.D;
            }
            return level switch
            {
                -5 => 0x46,
                -4 => 0x3C,
                -3 => 0x32,
                -2 => 0x28,
                -1 => 0x1E,
                1 => 0x0F,
                2 => 0x0A,
                3 => 0x05,
                4 => 0x01,
                5 => 0x01,
                _ => TouchDefaultAreaBcdeSensitivity,
            };
        }

        /// <summary>
        /// Unpacks the touch slots of a frame body: slot <c>i</c> is bit <c>i % 5</c> of body byte <c>i / 5</c>, so the
        /// result holds the physical sensors in bits 0 to 33 and the unused fifth bit of the last body byte in bit 34.
        /// Only the five low bits of each body byte are read.
        /// </summary>
        /// <param name="body">The seven body bytes between the frame delimiters.</param>
        /// <returns>The touch slots in bits 0 to <see cref="TouchSlotCount"/> - 1.</returns>
        /// <exception cref="ArgumentException"><paramref name="body"/> does not hold <see cref="TouchBodyLength"/> bytes.</exception>
        internal static long DecodeTouchBody(ReadOnlySpan<byte> body)
        {
            if (body.Length != TouchBodyLength)
            {
                throw new ArgumentException("A touch frame body holds seven bytes.", nameof(body));
            }
            var slots = 0L;
            for (var i = 0; i < TouchSlotCount; i++)
            {
                if ((body[i / TouchBitsPerByte] & (1 << (i % TouchBitsPerByte))) != 0)
                {
                    slots |= 1L << i;
                }
            }
            return slots;
        }

        /// <summary>Copies decoded touch slots into one state per slot.</summary>
        /// <param name="slots">The touch slots, see <see cref="DecodeTouchBody"/>.</param>
        /// <param name="states">Receives slot <c>i</c> at index <c>i</c>; at least <see cref="TouchSlotCount"/> entries.</param>
        /// <exception cref="ArgumentException"><paramref name="states"/> holds fewer than <see cref="TouchSlotCount"/> entries.</exception>
        internal static void UnpackTouchSlots(long slots, Span<bool> states)
        {
            if (states.Length < TouchSlotCount)
            {
                throw new ArgumentException("The touch states need one entry per touch slot.", nameof(states));
            }
            for (var i = 0; i < TouchSlotCount; i++)
            {
                states[i] = (slots & (1L << i)) != 0;
            }
        }

        /// <summary>Returns the shortest IO4 input report that holds the button word of a bank.</summary>
        /// <param name="bank">The button bank, 0 for player 1.</param>
        /// <returns>The minimum report length, including the report ID: 31 for bank 0 and 33 for bank 1.</returns>
        internal static int Io4MinimumReportLength(int bank)
        {
            return Io4ButtonWordOffset + (bank * 2) + 2;
        }

        /// <summary>
        /// Decodes the eight ring buttons of an IO4 bank. They are active low in the little-endian word of the bank,
        /// A1 to A8 at word bits 2, 3, 0, 15, 14, 13, 12 and 11.
        /// </summary>
        /// <param name="report">The input report, including the report ID; at least <see cref="Io4MinimumReportLength"/> bytes.</param>
        /// <param name="bank">The button bank, 0 for player 1.</param>
        /// <returns>A1 to A8 in bits 0 to 7.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="bank"/> is not 0 or 1.</exception>
        internal static int DecodeIo4RingButtons(ReadOnlySpan<byte> report, int bank)
        {
            var word = ReadIo4Word(report, bank);
            var ringBits = Io4RingBits;
            var buttons = 0;
            for (var i = 0; i < Io4RingButtonCount; i++)
            {
                if ((word & (1 << ringBits[i])) == 0)
                {
                    buttons |= 1 << i;
                }
            }
            return buttons;
        }

        /// <summary>Returns whether one bit of the little-endian word of an IO4 bank is set.</summary>
        /// <param name="report">The input report, including the report ID; at least <see cref="Io4MinimumReportLength"/> bytes.</param>
        /// <param name="bank">The button bank, 0 for player 1.</param>
        /// <param name="bit">The word bit, 0 to 15.</param>
        /// <returns>True when the bit is set.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="bank"/> is not 0 or 1.</exception>
        internal static bool IsIo4WordBitSet(ReadOnlySpan<byte> report, int bank, int bit)
        {
            return (ReadIo4Word(report, bank) & (1 << bit)) != 0;
        }

        /// <summary>
        /// Decodes an IO4 input report into the button slots the desktop HID button ring publishes: A1 to A8 from the
        /// bank of the player (none for a player index other than 1 or 2), then Test (bank 0 word bit 9), P1 (bank 0
        /// word bit 1), Service (report byte 26, bit 0) and P2 (bank 0 word bit 6). The report ID is not checked.
        /// </summary>
        /// <param name="report">The input report, including the report ID.</param>
        /// <param name="player">The player index, 1 or 2; player 2 reads bank 1.</param>
        /// <param name="slots">Receives one state per <see cref="ButtonZone"/>; at least <see cref="ButtonSlotCount"/> entries.</param>
        /// <returns>
        /// True when decoded; false when the report is shorter than <see cref="Io4MinimumReportLength"/> of the bank,
        /// which leaves <paramref name="slots"/> unchanged.
        /// </returns>
        /// <exception cref="ArgumentException"><paramref name="slots"/> holds fewer than <see cref="ButtonSlotCount"/> entries.</exception>
        internal static bool TryDecodeIo4Slots(ReadOnlySpan<byte> report, int player, Span<bool> slots)
        {
            if (slots.Length < ButtonSlotCount)
            {
                throw new ArgumentException("The button states need one entry per button slot.", nameof(slots));
            }
            var bank = player == 2 ? 1 : 0;
            if (report.Length < Io4MinimumReportLength(bank))
            {
                return false;
            }
            slots.Slice(0, ButtonSlotCount).Clear();
            if (player == 1 || player == 2)
            {
                var ring = DecodeIo4RingButtons(report, bank);
                for (var i = 0; i < Io4RingButtonCount; i++)
                {
                    slots[i] = (ring & (1 << i)) != 0;
                }
            }
            slots[TestButtonSlot] = IsIo4WordBitSet(report, 0, Io4TestWordBit);
            slots[P1ButtonSlot] = IsIo4WordBitSet(report, 0, Io4SelectWordBit);
            slots[ServiceButtonSlot] = (report[Io4ServiceByteOffset] & Io4ServiceByteMask) != 0;
            slots[P2ButtonSlot] = IsIo4WordBitSet(report, 0, Io4ServiceWordBit);
            return true;
        }

        /// <summary>
        /// Decodes the buttons of one SEGA IO4 input report for the Android USB profile: ID <see cref="Io4ReportId"/>
        /// with a 63-byte payload whose button banks begin at payload offset 28. The ring buttons are decoded by
        /// <see cref="DecodeIo4RingButtons"/>; P1 is the active-high select switch in the bank 0 word, bit 1,
        /// independent of the bank, as the desktop button ring reads it. Test (word bit 9) and Service (word bit 6) are
        /// active high in the bank word, as the firmware's <c>native_to_io4</c> sets them.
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
            buttons = DecodeIo4RingButtons(report, bank);
            if (IsIo4WordBitSet(report, 0, Io4SelectWordBit))
            {
                buttons |= 1 << Io4P1Bit;
            }
            if (IsIo4WordBitSet(report, bank, Io4TestWordBit))
            {
                buttons |= 1 << Io4TestBit;
            }
            if (IsIo4WordBitSet(report, bank, Io4ServiceWordBit))
            {
                buttons |= 1 << Io4ServiceBit;
            }
            return true;
        }

        /// <summary>Reads the little-endian button word of an IO4 bank.</summary>
        /// <param name="report">The input report, including the report ID.</param>
        /// <param name="bank">The button bank, 0 for player 1.</param>
        /// <returns>The button word.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="bank"/> is not 0 or 1.</exception>
        private static int ReadIo4Word(ReadOnlySpan<byte> report, int bank)
        {
            if (bank < 0 || bank >= Io4BankCount)
            {
                throw new ArgumentOutOfRangeException(nameof(bank), bank, "The IO4 bank must be 0 or 1.");
            }
            var offset = Io4ButtonWordOffset + (bank * 2);
            return report[offset] | (report[offset + 1] << 8);
        }

        /// <summary>
        /// Encodes one LED board command: the sync byte, then the destination, the host address, the payload length
        /// plus one, the command, the payload and the additive checksum of those bytes. When escaping, a sync or escape
        /// byte in the body or checksum is written as the escape byte followed by the byte minus one.
        /// </summary>
        /// <param name="destination">The node address, 1 to 255.</param>
        /// <param name="command">The command byte.</param>
        /// <param name="payload">The payload, at most <see cref="LedMaxPayloadLength"/> bytes.</param>
        /// <param name="packet">
        /// Receives the encoded command; <see cref="LedMaxEncodedLength"/> bytes always suffice, and an unescaped command
        /// needs exactly six bytes more than the payload.
        /// </param>
        /// <param name="escape">
        /// Whether sync and escape bytes are escaped, as the Android LED session writes them; false writes every byte
        /// verbatim, as the desktop serial LED device always has.
        /// </param>
        /// <returns>The number of bytes written.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="destination"/> or the payload length is out of range, or <paramref name="packet"/> is too short.
        /// </exception>
        internal static int EncodeLedCommand(int destination, int command, ReadOnlySpan<byte> payload, Span<byte> packet,
                                             bool escape = true)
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
            return EncodeFrame(header, payload, packet, escape);
        }

        /// <summary>
        /// Encodes one LED board command into a new array, see
        /// <see cref="EncodeLedCommand(int, int, ReadOnlySpan{byte}, Span{byte}, bool)"/>.
        /// </summary>
        /// <param name="destination">The node address, 1 to 255.</param>
        /// <param name="command">The command byte.</param>
        /// <param name="payload">The payload, at most <see cref="LedMaxPayloadLength"/> bytes.</param>
        /// <param name="escape">Whether sync and escape bytes are escaped; false writes every byte verbatim.</param>
        /// <returns>The encoded command.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="destination"/> or the payload length is out of range.</exception>
        internal static byte[] EncodeLedCommand(int destination, int command, ReadOnlySpan<byte> payload, bool escape = true)
        {
            Span<byte> packet = stackalloc byte[LedMaxEncodedLength];
            var length = EncodeLedCommand(destination, command, payload, packet, escape);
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
            return EncodeFrame(header, payload, destination, true);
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
        internal static IReadOnlyList<RosenLedTerminalStep> CreateTerminalBlackout(int node, int ledBase, bool cabinet)
        {
            if (ledBase < 0 || ledBase + RingLampCount - 1 > LedMaxIndex)
            {
                throw new ArgumentOutOfRangeException(nameof(ledBase), ledBase, "The ring LED base must be 0 to 24.");
            }
            var steps = new List<RosenLedTerminalStep>(RingLampCount + 2);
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
        private static RosenLedTerminalStep CreateTerminalStep(int node, int command, ReadOnlySpan<byte> payload)
        {
            return new RosenLedTerminalStep(command, EncodeLedCommand(node, command, payload),
                EncodeLedReply(node, command, LedStatusOk, LedReportOk, ReadOnlySpan<byte>.Empty));
        }

        /// <summary>Writes the sync byte, the header and payload, and the additive checksum of the header and payload.</summary>
        /// <param name="header">The frame header bytes.</param>
        /// <param name="payload">The payload bytes.</param>
        /// <param name="packet">Receives the frame.</param>
        /// <param name="escape">Whether sync and escape bytes after the sync byte are escaped.</param>
        /// <returns>The number of bytes written.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="packet"/> is too short.</exception>
        private static int EncodeFrame(ReadOnlySpan<byte> header, ReadOnlySpan<byte> payload, Span<byte> packet, bool escape)
        {
            var bodyLength = header.Length + payload.Length + 1;
            if (packet.Length < 1 + (escape ? 2 * bodyLength : bodyLength))
            {
                throw new ArgumentOutOfRangeException(nameof(packet), packet.Length, "The LED packet buffer is too short.");
            }
            var length = 0;
            packet[length++] = LedSync;
            var sum = 0;
            foreach (var value in header)
            {
                sum = (sum + value) & 255;
                length = WriteBodyByte(packet, length, value, escape);
            }
            foreach (var value in payload)
            {
                sum = (sum + value) & 255;
                length = WriteBodyByte(packet, length, value, escape);
            }
            return WriteBodyByte(packet, length, (byte)sum, escape);
        }

        /// <summary>Writes one byte after the sync byte, escaping a sync or escape byte when requested.</summary>
        /// <param name="packet">The packet.</param>
        /// <param name="length">The current length.</param>
        /// <param name="value">The byte.</param>
        /// <param name="escape">Whether a sync or escape byte is escaped.</param>
        /// <returns>The new length.</returns>
        private static int WriteBodyByte(Span<byte> packet, int length, byte value, bool escape)
        {
            if (escape && (value == LedSync || value == LedEscape))
            {
                packet[length++] = LedEscape;
                value = (byte)(value - 1);
            }
            packet[length++] = value;
            return length;
        }
    }

    /// <summary>One fixed command of the terminal ring blackout and the acknowledgement that confirms it.</summary>
    internal sealed class RosenLedTerminalStep
    {
        /// <summary>Creates a step.</summary>
        /// <param name="command">The command byte.</param>
        /// <param name="packet">The encoded command.</param>
        /// <param name="expectedReply">The encoded acknowledgement of a successful command.</param>
        internal RosenLedTerminalStep(int command, byte[] packet, byte[] expectedReply)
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
    /// Frames the Rosen serial touch stream across arbitrary chunk boundaries. A frame is the
    /// <see cref="RosenProtocol.TouchFrameLength"/>-byte window that starts with <c>(</c>, carries seven body bytes and
    /// ends with <c>)</c>; a window that ends with any other byte is dropped, and framing resumes at the next <c>(</c>
    /// inside it. With body validation, which the Android USB profile uses, a body byte above 31 drops the window as soon
    /// as it arrives, so <c>(</c> restarts a frame and only seven body bytes of 0 to 31 commit. Without it, which is
    /// the desktop serial touch panel's framing, any body byte is accepted and only its five low bits are read.
    /// </summary>
    internal sealed class RosenTouchStreamParser
    {
        /// <summary>The bytes of the window being read, starting with the start byte.</summary>
        private readonly byte[] _frame = new byte[RosenProtocol.TouchFrameLength];
        /// <summary>Whether a body byte above <see cref="RosenProtocol.TouchMaxBodyValue"/> drops the window.</summary>
        private readonly bool _validateBody;
        /// <summary>The number of bytes in <see cref="_frame"/>; zero outside a frame.</summary>
        private int _length;

        /// <summary>Creates a parser that validates the body bytes, as the Android USB profile reads the stream.</summary>
        internal RosenTouchStreamParser() : this(true)
        {
        }

        /// <summary>Creates a parser.</summary>
        /// <param name="validateBody">
        /// Whether a body byte above <see cref="RosenProtocol.TouchMaxBodyValue"/> drops the window; false keeps the
        /// desktop serial touch panel's framing, which reads only the five low bits of any body byte.
        /// </param>
        internal RosenTouchStreamParser(bool validateBody)
        {
            _validateBody = validateBody;
        }

        /// <summary>Gets whether a frame was started and not yet committed or dropped.</summary>
        internal bool InFrame => _length > 0;

        /// <summary>Discards a partial frame, for example after bytes of the stream were lost.</summary>
        internal void Reset()
        {
            _length = 0;
        }

        /// <summary>
        /// Consumes bytes up to and including the next committed frame. Call repeatedly until it returns false to read
        /// every frame of a chunk in order.
        /// </summary>
        /// <param name="chunk">The unread bytes; advanced past the consumed bytes.</param>
        /// <param name="slots">
        /// Receives the touch slots of a committed frame, see <see cref="RosenProtocol.DecodeTouchBody"/>: the physical
        /// sensors in bits 0 to 33 and the unused fifth bit of the last body byte in bit 34; otherwise zero.
        /// </param>
        /// <returns>True when a frame was committed; false when the chunk is exhausted.</returns>
        internal bool TryRead(ref ReadOnlySpan<byte> chunk, out long slots)
        {
            slots = 0;
            while (chunk.Length > 0)
            {
                var value = chunk[0];
                chunk = chunk.Slice(1);
                if (_length == 0 && value != RosenProtocol.TouchFrameStart)
                {
                    continue;
                }
                _frame[_length++] = value;
                if (_length == RosenProtocol.TouchFrameLength)
                {
                    if (value == RosenProtocol.TouchFrameEnd)
                    {
                        _length = 0;
                        slots = RosenProtocol.DecodeTouchBody(_frame.AsSpan(1, RosenProtocol.TouchBodyLength));
                        return true;
                    }
                    Resynchronize();
                }
                else if (_validateBody && _length > 1 && value > RosenProtocol.TouchMaxBodyValue)
                {
                    Resynchronize();
                }
            }
            return false;
        }

        /// <summary>Drops the window and keeps its bytes from the next start byte after the first one, if any.</summary>
        private void Resynchronize()
        {
            var next = _frame.AsSpan(1, _length - 1).IndexOf(RosenProtocol.TouchFrameStart);
            if (next < 0)
            {
                _length = 0;
                return;
            }
            next++;
            _length -= next;
            _frame.AsSpan(next, _length).CopyTo(_frame);
        }
    }

    /// <summary>One validated LED board reply; its payload stays in the parser until the next read.</summary>
    internal readonly struct RosenLedReply
    {
        /// <summary>Creates a reply.</summary>
        /// <param name="source">The replying node address.</param>
        /// <param name="command">The acknowledged command.</param>
        /// <param name="status">The reply status.</param>
        /// <param name="report">The reply report.</param>
        internal RosenLedReply(int source, int command, int status, int report)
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
        internal bool IsSuccess => Status == RosenProtocol.LedStatusOk && Report == RosenProtocol.LedReportOk;
    }

    /// <summary>
    /// Parses LED board replies across arbitrary chunk boundaries. An unescaped sync byte restarts a frame; a frame is
    /// complete when its length byte is satisfied, and is reported only when it is addressed to the host, holds at
    /// least the status, command and report, and its additive checksum matches. Matching the source node and the
    /// expected command is left to the caller.
    /// </summary>
    internal sealed class RosenLedReplyParser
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
        internal bool TryRead(ref ReadOnlySpan<byte> chunk, out RosenLedReply reply)
        {
            reply = default;
            while (chunk.Length > 0)
            {
                var value = (int)chunk[0];
                chunk = chunk.Slice(1);
                if (!_escape && value == RosenProtocol.LedSync)
                {
                    _active = true;
                    _length = 0;
                    continue;
                }
                if (!_active)
                {
                    continue;
                }
                if (!_escape && value == RosenProtocol.LedEscape)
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
                if (_length >= 7 && sum == _buffer[_length - 1] && _buffer[0] == RosenProtocol.LedHostAddress)
                {
                    _payloadLength = _length - 7;
                    reply = new RosenLedReply(_buffer[1], _buffer[4], _buffer[3], _buffer[5]);
                    return true;
                }
            }
            return false;
        }
    }
}
