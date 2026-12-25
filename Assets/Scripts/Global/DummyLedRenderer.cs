using MajdataPlay.IO;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
#if GODOT
using Color = MajdataPlay.GodotPlayer.LedColor;
using SpriteRenderer = Godot.Control;
#else
using UnityEngine;
#endif

#nullable enable

namespace MajdataPlay
{
#if GODOT
    /// <summary>Applies the original cabinet program to the active indicator nodes from Init.</summary>
    internal sealed class DummyLedRenderer
#else
    [DontDestroyOnLoad]
    internal sealed class DummyLedRenderer: MajComponent
#endif
    {
        /// <summary>Enabled indicators in Unity child order.</summary>
        SpriteRenderer[] _dummyLights = Array.Empty<SpriteRenderer>();

        /// <summary>Latest unscaled colors from the cabinet program.</summary>
        readonly static Color[] _ledRingColors = new Color[8];
#if GODOT
        /// <summary>Gets the ring colors last published by the cabinet program.</summary>
        internal static ReadOnlySpan<Color> RingColors => _ledRingColors;

        /// <summary>Follows GetComponentsInChildren by omitting the initially inactive indicator children.</summary>
        /// <param name="root">The converted DummyLed scene object.</param>
        internal DummyLedRenderer(Godot.Node root)
        {
            _dummyLights = root.GetChildren().OfType<SpriteRenderer>().Where(light => light.Visible).ToArray();
        }
#else
        protected override void Awake()
        {
            base.Awake();
            Majdata<DummyLedRenderer>.SetAsSingleton(this);
            _dummyLights = GameObject.GetComponentsInChildren<SpriteRenderer>();
        }
#endif
        /// <summary>Copies the current ring state before device brightness scaling.</summary>
        /// <param name="colors">Button colors in the order used by the cabinet.</param>
        public static void SetLedRingColorData(ReadOnlySpan<Color> colors)
        {
            colors.CopyTo(_ledRingColors);
        }
        /// <summary>Applies cached colors to the active indicators.</summary>
        internal void OnLateUpdate()
        {
            var ledColors = _ledRingColors.AsSpan();
            for (var i = 0; i < _dummyLights.Length; i++)
            {
#if GODOT
                _dummyLights[i].SelfModulate = ledColors[i].Value;
#else
                _dummyLights[i].color = ledColors[i];
#endif
            }
        }
    }
}
