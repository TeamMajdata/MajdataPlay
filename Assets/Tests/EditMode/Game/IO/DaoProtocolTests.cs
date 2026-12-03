#nullable enable
using System;
using MajdataPlay.IO;
using NUnit.Framework;
using UnityEngine;

namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>Verifies the platform-neutral Dao (Maimoller) HID report codec shared by standalone and Android transports.</summary>
    public class DaoProtocolTests
    {
        /// <summary>Checks the input mapping of every payload byte for numbered and unnumbered reports.</summary>
        /// <param name="reportId">The report ID in byte 0.</param>
        [TestCase((byte)0)]
        [TestCase((byte)1)]
        public void TryDecodeInput_MapsPayloadBytes(byte reportId)
        {
            var report = new byte[] { reportId, 0x01, 0x80, 0x02, 0x01, 0x80, 0x81, 0x04 };
            var sensors = new bool[35];
            var buttons = new bool[12];

            Assert.That(DaoProtocol.TryDecodeInput(report, sensors, buttons), Is.True);

            Assert.That(sensors[0], Is.True, "payload byte 0 bit 0 is A1");
            Assert.That(sensors[15], Is.True, "payload byte 1 bit 7 is B8");
            Assert.That(sensors[17], Is.True, "payload byte 2 bit 1 is C2");
            Assert.That(sensors[16], Is.False);
            Assert.That(sensors[18], Is.True, "payload byte 3 bit 0 is D1");
            Assert.That(sensors[33], Is.True, "payload byte 4 bit 7 is E8");
            Assert.That(buttons[0], Is.True, "payload byte 5 bit 0 is ring button 1");
            Assert.That(buttons[7], Is.True, "payload byte 5 bit 7 is ring button 8");
            Assert.That(buttons[8], Is.True, "payload byte 6 mask 4 is button 8");
            Assert.That(buttons[9] || buttons[10] || buttons[11], Is.False);
        }

        /// <summary>Checks that the four function-button masks map to buttons 8 to 11.</summary>
        /// <param name="mask">The payload byte 6 mask.</param>
        /// <param name="button">The expected button index.</param>
        [TestCase((byte)4, 8)]
        [TestCase((byte)8, 9)]
        [TestCase((byte)1, 10)]
        [TestCase((byte)2, 11)]
        public void TryDecodeInput_MapsFunctionButtons(byte mask, int button)
        {
            var report = new byte[8];
            report[7] = mask;
            var buttons = new bool[12];

            DaoProtocol.TryDecodeInput(report, new bool[34], buttons);

            for (var i = 8; i < 12; i++)
            {
                Assert.That(buttons[i], Is.EqualTo(i == button), $"button {i}");
            }
        }

        /// <summary>Checks that longer reports are accepted and short reports leave the previous states unchanged.</summary>
        [Test]
        public void TryDecodeInput_AcceptsLongReportsAndRejectsShortOnes()
        {
            var sensors = new bool[35];
            var buttons = new bool[12];
            sensors[34] = true;
            var longReport = new byte[64];
            longReport[1] = 1;

            Assert.That(DaoProtocol.TryDecodeInput(longReport, sensors, buttons), Is.True);
            Assert.That(sensors[0], Is.True);
            Assert.That(sensors[34], Is.True, "the reserved slot is left unchanged");

            Assert.That(DaoProtocol.TryDecodeInput(new byte[7], sensors, buttons), Is.False);
            Assert.That(sensors[0], Is.True, "a rejected report keeps the previous states");
            Assert.Throws<ArgumentException>(() => DaoProtocol.TryDecodeInput(new byte[8], new bool[33], buttons));
        }

        /// <summary>Checks the output framing, truncation, brightness scaling and zero padding.</summary>
        [Test]
        public void EncodeOutput_WritesFramedReport()
        {
            var colors = new Color[8];
            colors[0] = new Color(1f, .5f, .001f);
            colors[7] = new Color(0f, 0f, 1f);
            var buffer = new byte[64];
            Array.Fill(buffer, (byte)0xAA);

            DaoProtocol.EncodeOutput(buffer, 2, colors, 200, .5f);

            Assert.That(buffer[0], Is.EqualTo(2));
            Assert.That(buffer[1], Is.EqualTo(127));
            Assert.That(buffer[2], Is.EqualTo(63));
            Assert.That(buffer[3], Is.EqualTo(0));
            Assert.That(buffer[24], Is.EqualTo(127), "LED 8 blue is the last triple byte");
            Assert.That(buffer[25], Is.EqualTo(100), "the cabinet brightness is scaled");
            Assert.That(buffer[26], Is.EqualTo(100), "the cabinet brightness drives the body light");
            Assert.That(buffer[27], Is.EqualTo(100), "the cabinet brightness drives the side light");
            Assert.That(buffer[28], Is.EqualTo(100), "the cabinet brightness drives the billboard red");
            Assert.That(buffer[29], Is.EqualTo(100), "the cabinet brightness drives the billboard green");
            Assert.That(buffer[30], Is.EqualTo(100), "the cabinet brightness drives the billboard blue");
            for (var i = 31; i < buffer.Length; i++)
            {
                Assert.That(buffer[i], Is.Zero, $"padding byte {i}");
            }
            Assert.Throws<ArgumentException>(() => DaoProtocol.EncodeOutput(new byte[25], 0, colors, 0, 1f));
        }

        /// <summary>
        /// Checks that the cabinet brightness drives the circle, body and side lights and the white billboard of a
        /// 64-byte report, and only the circle light of a short report, without overflowing it.
        /// </summary>
        [Test]
        public void EncodeOutput_DrivesBodyAndSideWhenTheReportHasRoom()
        {
            var colors = new Color[8];
            var full = new byte[64];
            DaoProtocol.EncodeOutput(full, 1, colors, 0x80, 1f);
            Assert.That(full[25], Is.EqualTo(0x80), "circle brightness");
            Assert.That(full[26], Is.EqualTo(0x80), "body brightness");
            Assert.That(full[27], Is.EqualTo(0x80), "side brightness");
            Assert.That(full[28], Is.EqualTo(0x80), "billboard red");
            Assert.That(full[29], Is.EqualTo(0x80), "billboard green");
            Assert.That(full[30], Is.EqualTo(0x80), "billboard blue");
            Assert.That(full[31], Is.Zero, "the indicator byte stays clear");

            var compact = new byte[26];
            DaoProtocol.EncodeOutput(compact, 1, colors, 0x80, 1f);
            Assert.That(compact[25], Is.EqualTo(0x80), "a 26-byte report carries only the circle brightness");

            var partial = new byte[27];
            DaoProtocol.EncodeOutput(partial, 1, colors, 0x80, 1f);
            Assert.That(partial[25], Is.EqualTo(0x80));
            Assert.That(partial[26], Is.Zero, "a 27-byte report has no room for the side brightness");
        }

        /// <summary>
        /// Checks that the white billboard follows the cabinet brightness and the brightness factor only in a report
        /// with room for the whole RGB triple, and stays dark with the cabinet light off.
        /// </summary>
        [Test]
        public void EncodeOutput_DrivesTheBillboardWhiteWhenTheReportHasRoom()
        {
            var colors = new Color[8];
            var noBillboard = new byte[30];
            DaoProtocol.EncodeOutput(noBillboard, 1, colors, 0xFF, 1f);
            Assert.That(noBillboard[27], Is.EqualTo(0xFF), "a 30-byte report still carries the side brightness");
            Assert.That(noBillboard[28], Is.Zero, "a 30-byte report has no room for the whole billboard triple");
            Assert.That(noBillboard[29], Is.Zero);

            var exact = new byte[31];
            DaoProtocol.EncodeOutput(exact, 1, colors, 200, .5f);
            Assert.That(exact[28], Is.EqualTo(100), "the billboard is scaled like the other cabinet lights");
            Assert.That(exact[29], Is.EqualTo(100));
            Assert.That(exact[30], Is.EqualTo(100));

            var dark = new byte[64];
            dark.AsSpan().Fill(0xAA);
            DaoProtocol.EncodeOutput(dark, 1, colors, 0, 1f);
            for (var i = 25; i < dark.Length; i++)
            {
                Assert.That(dark[i], Is.Zero, $"byte {i} is dark with the cabinet light off");
            }
        }
    }
}
