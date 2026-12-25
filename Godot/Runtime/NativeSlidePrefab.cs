#nullable enable
using Godot;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Reads the ordered transforms exported from a native SlideDrop prefab in Game or View.</summary>
    internal sealed class NativeSlidePrefab
    {
        /// <summary>Local XY coordinates and Z angles in degrees, followed by the judgment child.</summary>
        private readonly Vector3[] _poses;

        /// <summary>Gets the serialized shape used by SlideTables.</summary>
        internal string SlideType { get; }

        /// <summary>Gets the original child count used to divide a connection slide into timed segments.</summary>
        internal int ChildCount => _poses.Length;

        /// <summary>Reads a single prefab from the serialized NoteLoader array.</summary>
        /// <param name="field">Converted Notes root that owns the resolved prefab data.</param>
        /// <param name="index">Index from the source slide shape table.</param>
        /// <exception cref="InvalidOperationException">The requested native prefab or its poses are missing.</exception>
        internal NativeSlidePrefab(Playfield field, int index)
        {
            using var shapeKey = new StringName($"slide_{index}_shape");
            using var posesKey = new StringName($"slide_{index}_poses");
            if (!field.HasMeta(shapeKey) || !field.HasMeta(posesKey))
            {
                throw new InvalidOperationException($"Missing native slide prefab at slot {index}.");
            }
            using var name = field.GetMeta(shapeKey);
            using var poses = field.GetMeta(posesKey);
            SlideType = name.AsString();
            _poses = poses.AsVector3Array();
            if (_poses.Length < 3)
            {
                throw new InvalidOperationException($"Incomplete slide transforms for {SlideType}.");
            }
        }

        /// <summary>Applies the original root rotation, X reflection and judgment child scale.</summary>
        /// <param name="view">Sprite slots owned by the current slide.</param>
        /// <param name="degrees">Counterclockwise rotation of the source root in degrees.</param>
        /// <param name="mirror">Whether the source root has negative X scale.</param>
        internal void Place(SlidePlayback view, float degrees, bool mirror)
        {
            var radians = Mathf.DegToRad(degrees);
            var sign = mirror ? -1f : 1f;
            for (var i = 0; i < view.Bars.Count; i++)
            {
                var child = _poses[i];
                var point = new Vector2(sign * child.X, child.Y).Rotated(radians);
                var bar = view.Bars[i];
                bar.localPosition = new Vector3(point.X, point.Y, 0f);
                bar.RotationDegrees = degrees + child.Z;
                bar.CanvasAngle = -Mathf.DegToRad(degrees + sign * child.Z);
                bar.localScale = new Vector3(sign * MathF.Abs(bar.localScale.X), bar.localScale.Y, 1f);
            }
            if (view.Result is { } result)
            {
                var child = _poses[^1];
                result.Position = new Vector2(sign * child.X, -child.Y).Rotated(-radians);
                result.Angle = -Mathf.DegToRad(degrees + sign * child.Z);
            }
        }
    }
}
