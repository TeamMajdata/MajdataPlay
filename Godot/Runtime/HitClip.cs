#nullable enable
using Godot;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Draws the active SpriteRenderers sampled from one Unity animator clip.</summary>
    internal sealed class HitClip
    {
        /// <summary>The source texture projected onto a unit rectangle at its recorded center.</summary>
        private static readonly Rect2 s_unit = new(-0.5f, -0.5f, 1, 1);

        /// <summary>Original Unity animation name.</summary>
        internal string Name { get; }

        /// <summary>Timebase of the Unity samples.</summary>
        private readonly float _rate;

        /// <summary>Gets the complete loop length in seconds for a sampled particle emitter.</summary>
        internal float Duration => (_frames.Length - 1) / _rate;

        /// <summary>Exclusive offsets into the active sprites for consecutive frames.</summary>
        private readonly int[] _frames;

        /// <summary>Indexes into the original sprite references.</summary>
        private readonly int[] _indices;

        /// <summary>Transformed right axis, down axis and center of each sampled renderer.</summary>
        private readonly Vector2[] _geometry;

        /// <summary>Tints and animated alpha values.</summary>
        private readonly Color[] _colors;

        /// <summary>Textures resolved by the converted resource.</summary>
        private readonly Texture2D[] _textures;

        /// <summary>True for sprites driven by the separate radial shader pass.</summary>
        private readonly bool[] _firework;

        /// <summary>Loads the exported sample arrays once, before any note is judged.</summary>
        /// <param name="source">Converted Unity clip library.</param>
        /// <param name="name">Animation clip in the source animator.</param>
        /// <exception cref="InvalidOperationException">Geometry and texture data are inconsistent.</exception>
        internal HitClip(Resource source, string name)
        {
            Name = name;
            _rate = source.GetMeta(name + "_rate").AsSingle();
            _frames = source.GetMeta(name + "_frames").AsInt32Array();
            _indices = source.GetMeta(name + "_indices").AsInt32Array();
            _geometry = source.GetMeta(name + "_samples").AsVector2Array();
            _colors = source.GetMeta(name + "_colors").AsColorArray();
            var textures = source.GetMeta(name + "_textures").AsGodotArray();
            var materials = source.GetMeta(name + "_materials").AsStringArray();
            _textures = new Texture2D[textures.Count];
            _firework = new bool[textures.Count];
            for (var i = 0; i < textures.Count; i++)
            {
                _textures[i] = textures[i].As<Texture2D>();
                _firework[i] = materials[i] == "Hanabi";
            }
            var complete = _geometry.Length == _colors.Length * 3 && _indices.Length == _colors.Length;
            if (!complete || _frames.Length < 2 || _frames[^1] != _indices.Length || _rate <= 0)
            {
                throw new InvalidOperationException($"Unexpected sprite samples in Unity clip {name}.");
            }
        }

        /// <summary>Draws one frame of the clip on its original material layer.</summary>
        /// <param name="layer">Current Godot draw callback target.</param>
        /// <param name="elapsed">Elapsed clip time in seconds.</param>
        /// <param name="pose">The spawned effect's original world position, scale and rotation.</param>
        /// <param name="firework">Whether the layer uses the original Hanabi shader.</param>
        /// <param name="tint">Optional grade tint supplied by the source hold renderer.</param>
        /// <returns>False after the final frame has been consumed.</returns>
        internal bool Draw(CanvasItem layer, float elapsed, in Transform2D pose, bool firework, Color? tint = null)
        {
            var frame = Math.Max(0, (int)(elapsed * _rate));
            if (frame >= _frames.Length - 1)
            {
                return false;
            }
            for (var i = _frames[frame]; i < _frames[frame + 1]; i++)
            {
                var index = _indices[i];
                if (_firework[index] != firework)
                {
                    continue;
                }
                var offset = 3 * i;
                var local = new Transform2D(_geometry[offset], _geometry[offset + 1], _geometry[offset + 2]);
                layer.DrawSetTransformMatrix(pose * local);
                var color = tint.HasValue ? _colors[i] * tint.Value : _colors[i];
                layer.DrawTextureRect(_textures[index], s_unit, false, color);
            }
            return true;
        }
    }
}
