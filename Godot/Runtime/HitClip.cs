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

        /// <summary>The same renderer's position in the next frame, or -1 when it does not exist there.</summary>
        private readonly int[] _next;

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
            var renderers = source.GetMeta(name + "_sources").AsInt32Array();
            var textures = source.GetMeta(name + "_textures").AsGodotArray();
            var materials = source.GetMeta(name + "_materials").AsStringArray();
            _textures = new Texture2D[textures.Count];
            _firework = new bool[textures.Count];
            for (var i = 0; i < textures.Count; i++)
            {
                _textures[i] = textures[i].As<Texture2D>();
                _firework[i] = materials[i] == "Hanabi";
            }
            var complete = _geometry.Length == _colors.Length * 3 && _indices.Length == _colors.Length &&
                renderers.Length == _indices.Length;
            if (!complete || _frames.Length < 2 || _frames[^1] != _indices.Length || _rate <= 0)
            {
                throw new InvalidOperationException($"Unexpected sprite samples in Unity clip {name}.");
            }
            _next = new int[_indices.Length];
            for (var frame = 0; frame < _frames.Length - 1; frame++)
            {
                var following = Math.Min(frame + 2, _frames.Length - 1);
                var candidates = renderers.AsSpan(_frames[frame + 1], _frames[following] - _frames[frame + 1]);
                for (var i = _frames[frame]; i < _frames[frame + 1]; i++)
                {
                    var match = candidates.IndexOf(renderers[i]);
                    _next[i] = match < 0 ? -1 : _frames[frame + 1] + match;
                }
            }
        }

        /// <summary>Draws the clip between two samples on its original material layer.</summary>
        /// <param name="layer">Current Godot draw callback target.</param>
        /// <param name="elapsed">Elapsed clip time in seconds.</param>
        /// <param name="pose">The spawned effect's original world position, scale and rotation.</param>
        /// <param name="firework">Whether the layer uses the original Hanabi shader.</param>
        /// <param name="tint">Optional grade tint supplied by the source hold renderer.</param>
        /// <returns>False after the final frame has been consumed.</returns>
        internal bool Draw(CanvasItem layer, float elapsed, in Transform2D pose, bool firework, Color? tint = null)
        {
            var frame = new ClipFrame(elapsed, _rate, _frames.Length - 1);
            if (frame.Index >= _frames.Length - 1)
            {
                return false;
            }
            for (var i = _frames[frame.Index]; i < _frames[frame.Index + 1]; i++)
            {
                var index = _indices[i];
                if (_firework[index] != firework)
                {
                    continue;
                }
                var (local, color) = Sample(i, frame.Weight);
                if (color.A <= 0 || Mathf.IsZeroApprox(local.Determinant()))
                {
                    continue;
                }
                layer.DrawSetTransformMatrix(pose * local);
                if (tint.HasValue)
                {
                    color *= tint.Value;
                }
                layer.DrawTextureRect(_textures[index], s_unit, false, color);
            }
            return true;
        }

        /// <summary>Blends a recorded renderer with its own pose in the next frame.</summary>
        /// <param name="current">Position of the renderer in the sample arrays.</param>
        /// <param name="weight">Progress towards the next frame.</param>
        /// <returns>The pose of the unit rectangle and its color.</returns>
        internal (Transform2D Pose, Color Color) Sample(int current, float weight)
        {
            var next = _next[current] < 0 ? current : _next[current];
            var pose = new Transform2D(Interpolate(current, next, 0, weight), Interpolate(current, next, 1, weight),
                Interpolate(current, next, 2, weight));
            return (pose, _colors[current].Lerp(_colors[next], weight));
        }

        /// <summary>Blends one recorded vector of a renderer between two frames.</summary>
        /// <param name="current">Sample at the current frame.</param>
        /// <param name="next">Sample at the next frame.</param>
        /// <param name="part">Zero for the right axis, one for the down axis, two for the center.</param>
        /// <param name="weight">Progress between both frames.</param>
        /// <returns>The interpolated vector.</returns>
        private Vector2 Interpolate(int current, int next, int part, float weight)
        {
            return _geometry[3 * current + part].Lerp(_geometry[3 * next + part], weight);
        }
    }
}
