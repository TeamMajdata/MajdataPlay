using System;
using System.Collections;
using System.Reflection;
using System.Threading.Tasks;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Calibrator;
using MajdataPlay.Tests;
using MajdataPlay.Tests.Game.Scenes.PlayMode.Support;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Global.PlayMode
{
    /// <summary>Reports scripted button and touch states to the input manager without hardware.</summary>
    internal sealed class FakeSceneInputDevice : IButtonRingDevice, ITouchPanelDevice
    {
        /// <summary>Gets the reported button states.</summary>
        internal bool[] Buttons { get; } = new bool[12];

        /// <summary>Gets the reported thirty-five physical sensor slots.</summary>
        internal bool[] Sensors { get; } = new bool[35];

        /// <inheritdoc/>
        public bool IsConnected => true;

        /// <inheritdoc/>
        public void OnPreUpdate()
        {
        }

        /// <inheritdoc/>
        public void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
            Buttons.AsSpan().CopyTo(states);
            hadOn.Clear();
            hadOff.Clear();
        }

        /// <inheritdoc/>
        public void ReadButtonEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks)
        {
            pressTicks.Clear();
            releaseTicks.Clear();
        }

        /// <inheritdoc/>
        public bool IsButtonCurrentlyOn(int index)
        {
            return Buttons[index];
        }

        /// <inheritdoc/>
        public void ReadTouchPanel(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
            Sensors.AsSpan().CopyTo(states);
            hadOn.Clear();
            hadOff.Clear();
        }

        /// <inheritdoc/>
        public void ReadTouchPanelEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks)
        {
            pressTicks.Clear();
            releaseTicks.Clear();
        }

        /// <inheritdoc/>
        public bool IsSensorCurrentlyOn(int index)
        {
            return Sensors[index];
        }
    }
}
