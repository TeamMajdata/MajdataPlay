#nullable enable
using Godot;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Applies UiBackdropPanel's material values from Unity's preview resolution to the live Godot viewport.</summary>
    internal sealed class BackdropPanel
    {
        /// <summary>The authored panel control.</summary>
        private readonly Control _owner;

        /// <summary>Source shader values and optical tile mapping from UiGlassOpticsAtlas.</summary>
        private readonly Godot.Collections.Dictionary _values;

        /// <summary>The logical source rectangle used to normalize Unity vertex coordinates.</summary>
        private readonly Vector4 _rect;

        /// <summary>Whether the panel's glass surface uses native, resizable rounded corners.</summary>
        private readonly bool _rounded;

        /// <summary>The concentric difficulty ring referenced by a liquid cover decoration.</summary>
        private readonly Control? _inlay;

        /// <summary>The active per-instance shader and screen-copy parameters.</summary>
        private ShaderMaterial? _material;

        /// <summary>Reads a resolved source instance, including its material and capture stage.</summary>
        /// <param name="owner">Control corresponding to one UiBackdropPanel.</param>
        internal BackdropPanel(Control owner)
        {
            _owner = owner;
            if (owner.HasMeta("cover_frame"))
            {
                _values = owner.GetMeta("cover_frame").AsGodotDictionary();
                _inlay = owner.GetParent().GetNode<Control>(_values["inlay"].AsString());
                return;
            }
            _values = owner.GetMeta("backdrop").AsGodotDictionary();
            _rect = _values["rect"].AsVector4();
            _rounded = _values["_BackdropIsRoundedRect"].AsSingle() > 0.5f;
            _owner.Resized += UpdateSize;
        }

        /// <summary>Resolves the original capture stage and shader profile for the current rendering mode.</summary>
        /// <returns>True when the glass material replaced the normal theme.</returns>
        internal bool Apply()
        {
            _material = null;
            var frame = _inlay != null;
            var liquidOnly = frame || _values["liquidOnly"].AsBool();
            if (!BackdropCapture.Enabled || (liquidOnly && !BackdropCapture.Liquid))
            {
                return false;
            }
            var queue = _values["captureQueue"].AsInt32();
            BackdropCapture.Require(queue);
            _owner.ZAsRelative = false;
            var drawQueue = frame ? _owner.GetMeta("liquid_queue").AsInt32() : _values["queue"].AsInt32();
            _owner.ZIndex = Math.Max(queue, drawQueue) - BackdropCapture.TransparentQueue;
            var shader = frame ? "CoverDecorationGlass" : "PvGlass";
            var material = new ShaderMaterial { Shader = GD.Load<Shader>($"res://Runtime/{shader}.gdshader") };
            foreach (var entry in _values)
            {
                var name = entry.Key.AsString();
                if (name.StartsWith('_'))
                {
                    material.SetShaderParameter(name, entry.Value);
                }
            }
            _material = material;
            _owner.Material = material;
            UpdateClip();
            if (frame)
            {
                UpdateInlay();
                return true;
            }
            var mesh = _owner.HasMeta("ui_legacy");
            material.SetShaderParameter("atlas_mesh", mesh);
            if (mesh)
            {
                material.SetShaderParameter("_PanelBaseTex", _owner.GetMeta("ui_legacy_atlas"));
            }
            else if (_owner is TextureRect image)
            {
                material.SetShaderParameter("_PanelBaseTex", image.Texture);
            }
            if (_owner.HasMeta("tint_atlas"))
            {
                material.SetShaderParameter("_LiquidTintSourceTex", _owner.GetMeta("tint_atlas"));
            }
            var liquid = BackdropCapture.Liquid;
            material.SetShaderParameter("MAJ_UI_LIQUID_STYLE", liquid ? 1f : 0f);
            if (liquid)
            {
                PanelOptics.Bind(material, _values.ContainsKey("_LiquidContourUV"));
            }
            UpdateSize();
            return true;
        }

        /// <summary>Maps QualityUiImage's live UV0 inlay components onto the cover material.</summary>
        internal void UpdateInlay()
        {
            if (_material == null || _inlay == null)
            {
                return;
            }
            var width = _owner.Size.X;
            var radius = width > 0f ? 0.5f * _inlay.Size.X / width : 0f;
            var opacity = _inlay.Visible ? Mathf.Clamp(_inlay.SelfModulate.A, 0f, 1f) : 0f;
            _material.SetShaderParameter("inlay", new Vector2(radius, opacity));
        }

        /// <summary>Recomputes the native rounded rectangle's local axes during category motion.</summary>
        private void UpdateSize()
        {
            if (_material == null)
            {
                return;
            }
            var rect = _rect;
            if (_rounded)
            {
                var size = _owner.Size;
                var pivot = _owner.PivotOffsetRatio * size;
                rect = new Vector4(-pivot.X, pivot.Y - size.Y, size.X, size.Y);
                var logical = new Vector4(rect.X + size.X / 2, rect.Y + size.Y / 2, size.X / 2, size.Y / 2);
                _material.SetShaderParameter("_LiquidGlassRect", logical);
            }
            _material.SetShaderParameter("original_rect", rect);
        }

        /// <summary>Maps the display circle and safe sampling inset to the current screen texture.</summary>
        internal void UpdateClip()
        {
            if (_material == null)
            {
                return;
            }
            var role = _values["role"].AsString();
            var board = role == "Board";
            var clipBoard = board && BackdropCapture.Liquid && _values["clipBoard"].AsBool();
            if (board && !clipBoard)
            {
                return;
            }
            if (_owner.GetPath().ToString().Contains("/Sub_Display/", StringComparison.Ordinal))
            {
                return;
            }
            var display = PlayerSession.Instance.Display;
            var viewport = _owner.GetViewportRect().Size;
            if (!display.HasArea() || viewport.X <= 0 || viewport.Y <= 0)
            {
                return;
            }
            var center = display.GetCenter() / viewport;
            var axes = 2f * viewport / display.Size;
            var x = new Vector4(axes.X, 0f, -center.X * axes.X, 1f);
            var y = new Vector4(0f, axes.Y, -center.Y * axes.Y, 0f);
            var resolution = (Vector2)_owner.GetViewport().GetTexture().GetSize();
            var scale = BackdropCapture.Liquid ? 1f : 0.25f;
            var step = axes / (resolution * scale).Ceil().Max(Vector2.One);
            var inset = 2f * step.Length();
            _material.SetShaderParameter("capture_x", x);
            _material.SetShaderParameter("capture_y", y);
            _material.SetShaderParameter("capture_bounds", new Vector4(center.X, center.Y, Math.Max(0f, 1f - inset), 0f));
            if (_inlay == null)
            {
                _material.SetShaderParameter("_MajUiPanelCaptureHasCoverage", clipBoard ? 1f : 0f);
            }
        }
    }
}
