#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Adapts the top-origin clockwise filled image used by the original button controller.</summary>
    internal sealed class SceneFill
    {
        /// <summary>The exact texture and rectangle exported by Unity.</summary>
        private readonly TextureRect _source;

        /// <summary>Per-image clipping parameters, independent of any shared source atlas.</summary>
        private readonly ShaderMaterial _material;

        /// <summary>Last value published by the hold motion.</summary>
        private float _amount;

        /// <summary>Preserves the source color, alpha and geometry of the hold image.</summary>
        /// <param name="source">The resolved serialized hold circle reference.</param>
        internal SceneFill(TextureRect source)
        {
            _source = source;
            _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Runtime/ImageFill.gdshader") };
            _material.SetShaderParameter("radial", true);
            _material.SetShaderParameter("extent", source.Size);
            _source.Material = _material;
        }

        /// <summary>Gets or sets the original radial fill fraction.</summary>
        internal float fillAmount
        {
            get => _amount;
            set
            {
                _amount = value;
                _material.SetShaderParameter("amount", value);
            }
        }

        /// <summary>Gets or sets the image tint without affecting its child controls.</summary>
        internal Color color
        {
            get => _source.SelfModulate;
            set => _source.SelfModulate = value;
        }
    }
}
