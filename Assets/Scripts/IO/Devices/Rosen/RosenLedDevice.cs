#if UNITY_STANDALONE
#nullable enable
using System;
using System.IO;
using System.Threading;
using MajdataPlay.Settings;
using UnityEngine;

namespace MajdataPlay.IO
{
    /// <summary>
    /// The 15070-04 serial LED board. It writes unescaped <see cref="RosenProtocol"/> commands, as it always has: one
    /// <see cref="RosenProtocol.LedSetColorCommand"/> per changed lamp, then <see cref="RosenProtocol.LedCommitCommand"/>.
    /// </summary>
    internal sealed class RosenLedDevice : SerialDevice, ILedDevice
    {
        /// <summary>The unescaped commit command, <c>E0 11 01 01 3C 4F</c>.</summary>
        static readonly byte[] UpdatePacket = RosenProtocol.EncodeLedCommand(RosenProtocol.LedNode,
            RosenProtocol.LedCommitCommand, ReadOnlySpan<byte>.Empty, escape: false);
        readonly LedOutputState _output = new();
        readonly Color[] _lastColors = new Color[8];
        readonly bool _throttler;
        readonly float _brightness;
        readonly TimeSpan _pollingInterval;
        bool _forceUpdate = true;

        protected override string DaemonThreadName => "IO/Led Thread";
        protected override TimeSpan PollingInterval => _pollingInterval;

        public RosenLedDevice() : base(IODetector.LedDeviceSerialConnInfo)
        {
            var options = MajEnv.SystemSettings.IO.OutputDevice.Led;
            _brightness = Mathf.Clamp01(options.Brightness);
            _throttler = options.Throttler;
            var refreshRate = Math.Max(0, options.RefreshRateMs);
            if (IODetector.DeviceManufacturer == DeviceManufacturerOption.Yuan)
            {
                refreshRate = Math.Max(100, refreshRate);
            }
            _pollingInterval = TimeSpan.FromMilliseconds(refreshRate);
        }

        public void WriteLeds(ReadOnlySpan<Color> colors, byte cabinetBrightness)
        {
            _output.WriteLeds(colors, cabinetBrightness);
        }

        protected override void OnConnected(CancellationToken token)
        {
            base.OnConnected(token);
            _forceUpdate = true;
        }

        protected override void Update(CancellationToken token)
        {
            var stream = Stream ?? throw new IOException("LED serial device is disconnected.");
            Span<Color> colors = stackalloc Color[8];
            Span<byte> packet = stackalloc byte[RosenProtocol.LedUnescapedColorCommandLength];
            _output.ReadLeds(colors, out _);
            var needUpdate = false;
            for (var i = 0; i < colors.Length; i++)
            {
                if (!_forceUpdate && _throttler && _lastColors[i] == colors[i])
                {
                    continue;
                }
                stream.Write(BuildSetColorPacket(packet, i, colors[i], _brightness));
                needUpdate = true;
            }
            if (needUpdate)
            {
                stream.Write(UpdatePacket);
                colors.CopyTo(_lastColors);
            }
            _forceUpdate = false;
        }

        protected override void Parse(ReadOnlySpan<byte> data)
        {
            // This protocol only writes lighting commands; it has no input reports.
        }

        /// <summary>
        /// Encodes the unescaped <see cref="RosenProtocol.LedSetColorCommand"/> of one lamp; every channel is scaled by
        /// the brightness and truncated to a byte.
        /// </summary>
        /// <param name="packet">Receives the command; at least <see cref="RosenProtocol.LedUnescapedColorCommandLength"/> bytes.</param>
        /// <param name="index">The lamp index, 0 to <see cref="RosenProtocol.LedMaxIndex"/>.</param>
        /// <param name="color">The lamp color.</param>
        /// <param name="brightness">The brightness factor, 0 to 1.</param>
        /// <returns>The encoded command, a slice of <paramref name="packet"/>.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is out of range or <paramref name="packet"/> is too short.</exception>
        internal static ReadOnlySpan<byte> BuildSetColorPacket(Span<byte> packet, int index, Color color, float brightness)
        {
            var r = (byte)(color.r * 255 * brightness);
            var g = (byte)(color.g * 255 * brightness);
            var b = (byte)(color.b * 255 * brightness);
            Span<byte> payload = stackalloc byte[RosenProtocol.LedColorPayloadLength];
            RosenProtocol.EncodeLedColor(index, (r << 16) | (g << 8) | b, payload);
            var length = RosenProtocol.EncodeLedCommand(RosenProtocol.LedNode, RosenProtocol.LedSetColorCommand, payload,
                packet, escape: false);
            return packet.Slice(0, length);
        }
    }
}
#endif
