#nullable enable
using System;
using UnityEngine;

namespace MajdataPlay.IO
{
    /// <summary>
    /// The lighting view of an <see cref="AndroidUsbControllerDevice"/>. It buffers the eight ring colors and the cabinet
    /// brightness; the owner hands the latest frame to the driver of the active profile, which encodes it for the
    /// controller's latest-frame or acknowledged lighting outputs.
    /// </summary>
    internal sealed class AndroidUsbLedDevice : ILedDevice
    {
        /// <summary>The controller session that delivers the frame.</summary>
        private readonly AndroidUsbControllerDevice _owner;

        /// <summary>Creates the view.</summary>
        /// <param name="owner">The controller session that delivers the frame.</param>
        internal AndroidUsbLedDevice(AndroidUsbControllerDevice owner)
        {
            _owner = owner;
        }

        /// <summary>
        /// Gets whether the ring lighting output the plan declares is ready, see
        /// <see cref="AndroidUsbControllerDevice.IsLedConnected"/>; independent of the input streams.
        /// </summary>
        public bool IsConnected => _owner.IsLedConnected;

        /// <summary>Does nothing: <see cref="GameDeviceManager"/> ticks the owner once for all of its views.</summary>
        public void OnPreUpdate()
        {
        }

        /// <summary>Buffers eight ring colors and cabinet brightness for the controller session.</summary>
        /// <param name="colors">The ring colors, at least eight entries.</param>
        /// <param name="cabinetBrightness">The cabinet light brightness.</param>
        /// <exception cref="ArgumentException"><paramref name="colors"/> has fewer than eight entries.</exception>
        public void WriteLeds(ReadOnlySpan<Color> colors, byte cabinetBrightness)
        {
            _owner.WriteLeds(colors, cabinetBrightness);
        }
    }
}
