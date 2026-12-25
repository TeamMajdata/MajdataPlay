#nullable enable
using Godot;
using MajdataPlay.Rendering;
using System.Collections.Generic;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Translates the ordered scene-color captures of MajUiBackdropBridge to Godot canvas copies.</summary>
    internal static class BackdropCapture
    {
        /// <summary>Unity's default transparent queue maps to Godot's canvas Z origin.</summary>
        internal const int TransparentQueue = 3000;

        /// <summary>Retains one current-frame copy per required source queue.</summary>
        private static readonly Dictionary<int, BackBufferCopy> Copies = new();

        /// <summary>Canvas that owns capture nodes for the duration of the scene.</summary>
        private static Control? _canvas;

        /// <summary>Whether the active scene and original settings permit background capture.</summary>
        internal static bool Enabled => PlayerSession.CurrentScene != MajScenes.Game
            && MajEnv.SystemSettings.Rendering.GetEffectiveUIBackdropBlur();

        /// <summary>Whether the source material requires the baked optical textures.</summary>
        internal static bool Liquid => MajEnv.SystemSettings.Rendering.GetEffectiveUIBackdropStyle() == UiBackdropStyle.LiquidGlass;

        /// <summary>Remembers the scene canvas before binding any of its dynamic prefab instances.</summary>
        /// <param name="canvas">Root control shared by all three source capture stages.</param>
        internal static void Attach(Control canvas)
        {
            _canvas ??= canvas;
        }

        /// <summary>Requests the snapshot immediately before the relevant Unity render queue.</summary>
        /// <param name="queue">One of the original board, category and button body queues.</param>
        internal static void Require(int queue)
        {
            if (_canvas == null)
            {
                return;
            }
            if (!Copies.TryGetValue(queue, out var copy))
            {
                copy = new BackBufferCopy
                {
                    Name = $"Backdrop{queue}",
                    ZAsRelative = false,
                    ZIndex = queue - TransparentQueue - 1
                };
                _canvas.AddChild(copy);
                Copies.Add(queue, copy);
            }
            copy.CopyMode = BackBufferCopy.CopyModeEnum.Viewport;
        }

        /// <summary>Disables stale stages before refreshing all active glass materials.</summary>
        internal static void Reset()
        {
            foreach (var copy in Copies.Values)
            {
                copy.CopyMode = BackBufferCopy.CopyModeEnum.Disabled;
            }
        }

        /// <summary>Drops capture references when the owning scene leaves the tree.</summary>
        internal static void Detach()
        {
            Copies.Clear();
            _canvas = null;
        }
    }
}
