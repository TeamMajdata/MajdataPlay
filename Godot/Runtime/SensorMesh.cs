#nullable enable
using Godot;
using MajdataPlay.Settings;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Godot draw target for the border and full-area meshes of a physical touch sensor.</summary>
    internal sealed class SensorMesh
    {
        /// <summary>The IOManager child at this channel's original index.</summary>
        private readonly MeshInstance2D _target;

        /// <summary>Resolved collider surface, created only if requested.</summary>
        private ArrayMesh? _area;

        /// <summary>Resolved inward border, created only if requested.</summary>
        private ArrayMesh? _border;

        /// <summary>Last geometry selected by the source debug renderer.</summary>
        private SensorDebugStyle? _style;

        /// <summary>Last tint applied to the selected surface.</summary>
        private Color? _color;

        /// <summary>Last source position and scaling for the target display.</summary>
        private Vector4? _transform;

        /// <summary>Binds a physical sensor to the corresponding mesh node.</summary>
        /// <param name="target">Converted collider and border geometry.</param>
        internal SensorMesh(MeshInstance2D target)
        {
            _target = target;
        }

        /// <summary>Uploads one of the two triangle lists exported by Unity.</summary>
        /// <param name="name">The geometry metadata on the resolved sensor.</param>
        /// <returns>A triangle surface that can be reused for every frame.</returns>
        private ArrayMesh Build(string name)
        {
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = _target.GetMeta(name);
            var result = new ArrayMesh();
            result.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return result;
        }

        /// <summary>Shares the opening and closing state of the original debug panel.</summary>
        /// <param name="visible">Whether the area is visible.</param>
        internal void SetVisible(bool visible)
        {
            _target.Visible = visible;
        }

        /// <summary>Chooses the original border for RedGreen or the collider for filled styles.</summary>
        /// <param name="style">Requested visualization.</param>
        internal void SetStyle(SensorDebugStyle style)
        {
            if (_style == style)
            {
                return;
            }
            _style = style;
            if (style == SensorDebugStyle.RedGreen)
            {
                _target.Mesh = _border ??= Build("sensor_border");
            }
            else
            {
                _target.Mesh = _area ??= Build("sensor_triangles");
            }
        }

        /// <summary>Applies the original debug color and opacity at a state change.</summary>
        /// <param name="color">The active or idle sensor color.</param>
        internal void SetColor(Color color)
        {
            if (_color != color)
            {
                _color = color;
                _target.SelfModulate = color;
            }
        }

        /// <summary>Maps this mesh to the target display without changing gameplay collision data.</summary>
        /// <param name="transform">Scale and translation produced by DummyTouchPanelRenderer.</param>
        /// <param name="secondary">Whether the source selected the upper display.</param>
        internal void SetDisplayTransform(Vector4 transform, bool secondary)
        {
            if (_transform != transform)
            {
                _transform = transform;
                _target.Position = new Vector2(transform.Z, transform.W);
                _target.Scale = new Vector2(transform.X, transform.Y);
            }
        }
    }
}
