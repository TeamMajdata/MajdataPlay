using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using System;
#if GODOT
using Godot;
#else
using UnityEngine;
using UnityEngine.Rendering;
#endif

#nullable enable
namespace MajdataPlay
{
    /// <summary>Draws all mapped contacts as one batch of antialiased, texture-free quads.</summary>
#if GODOT
    internal sealed class TouchRadiusOverlay
    {
        /// <summary>The original A through D signed radii in draw order.</summary>
        private readonly Vector4[] _groups = new Vector4[TouchRadiusFrame.Capacity];

        /// <summary>Projected world-space contact batch.</summary>
        private readonly MultiMeshInstance2D _renderer;

        /// <summary>One unit quad per possible input sample.</summary>
        private readonly MultiMesh _mesh;

        /// <summary>Shader translated from the original TouchRadius fragment pass.</summary>
        private readonly ShaderMaterial _material;

        /// <summary>Binds the original input samples to a single canvas batch.</summary>
        /// <param name="parent">Persistent application host.</param>
        internal TouchRadiusOverlay(Node parent)
        {
            _mesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
                UseCustomData = true,
                Mesh = new QuadMesh { Size = Vector2.One * 2 },
                InstanceCount = TouchRadiusFrame.Capacity,
                VisibleInstanceCount = 0
            };
            _material = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://Runtime/TouchRadius.gdshader")
            };
            _renderer = new MultiMeshInstance2D
            {
                Name = nameof(TouchRadiusOverlay),
                Multimesh = _mesh,
                Material = _material,
                ZIndex = (int)RenderingServer.CanvasItemZMax
            };
            parent.AddChild(_renderer);
        }

        /// <summary>Projects contacts with the same transform as the sensor overlay.</summary>
        /// <param name="transform">The primary input-plane transform.</param>
        internal void Place(Transform2D transform)
        {
            _renderer.Transform = transform;
        }

        /// <summary>Clears the visible batch without releasing its storage.</summary>
        internal void Hide()
        {
            if (_renderer.Visible)
            {
                _renderer.Hide();
            }
        }
#else
    internal sealed class TouchRadiusOverlay : MonoBehaviour
    {
        /// <summary>Playfield positions of the quad corners.</summary>
        private readonly Vector3[] _vertices = new Vector3[TouchRadiusFrame.Capacity * 4];

        /// <summary>Local XY offsets, base radius and signed group E radius.</summary>
        private readonly Vector4[] _geometry = new Vector4[TouchRadiusFrame.Capacity * 4];

        /// <summary>Signed sample distances of groups A through D.</summary>
        private readonly Vector4[] _groups = new Vector4[TouchRadiusFrame.Capacity * 4];

        /// <summary>Button and sensor routing flags for each vertex.</summary>
        private readonly Vector2[] _targets = new Vector2[TouchRadiusFrame.Capacity * 4];

        /// <summary>Fixed triangle list shared by successive frames.</summary>
        private readonly int[] _indices = new int[TouchRadiusFrame.Capacity * 6];

        /// <summary>Mesh owned by this component.</summary>
        private Mesh? _mesh;

        /// <summary>Overlay material owned by this component.</summary>
        private Material? _material;

        /// <summary>Renderer disabled between touches.</summary>
        private MeshRenderer? _renderer;

        /// <summary>Avoids touching Unity render state on idle frames.</summary>
        private bool _visible;

        private void Awake()
        {
            var shader = Resources.Load<Shader>("Rendering/TouchRadius");
            if (shader == null || !shader.isSupported)
            {
                MajDebug.LogError(nameof(TouchRadiusOverlay), "Touch radius shader is missing or unsupported.");
                return;
            }
            _mesh = new Mesh { name = nameof(TouchRadiusOverlay) };
            _mesh.MarkDynamic();
            _material = new Material(shader);
            gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = gameObject.AddComponent<MeshRenderer>();
            _renderer.enabled = false;
            _renderer.sharedMaterial = _material;
            _renderer.sortingLayerName = "Debug";
            _renderer.sortingOrder = short.MaxValue;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _renderer.lightProbeUsage = LightProbeUsage.Off;
            _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            for (var i = 0; i < TouchRadiusFrame.Capacity; i++)
            {
                var start = i * 4;
                var index = i * 6;
                _indices[index] = start;
                _indices[index + 1] = start + 1;
                _indices[index + 2] = start + 2;
                _indices[index + 3] = start;
                _indices[index + 4] = start + 2;
                _indices[index + 5] = start + 3;
            }
        }

#endif

        /// <summary>Uses the radius sign to indicate hits without an extra vertex channel.</summary>
        /// <param name="group">Sampling result for one sensor group.</param>
        /// <returns>The reach, negated for a hit.</returns>
        private static float SignedRadius(TouchRadiusFrame.GroupRadius group)
        {
            return group.Hit ? -group.Reach : group.Reach;
        }

        /// <summary>Uploads the active quads and updates the mesh bounds for camera culling.</summary>
        /// <param name="samples">Nonempty contact span from the current input frame.</param>
        internal void Draw(ReadOnlySpan<TouchRadiusFrame.Sample> samples)
        {
#if !GODOT
            if (_mesh == null || _renderer == null)
            {
                return;
            }
#endif
            for (var i = 0; i < samples.Length; i++)
            {
                ref readonly var sample = ref samples[i];
                // Leave space for the outline and the centre marker even at zero radius.
                var outerAB = Mathf.Max(sample.A.Reach, sample.B.Reach);
                var outerCD = Mathf.Max(sample.C.Reach, sample.D.Reach);
                var outer = Mathf.Max(Mathf.Max(outerAB, outerCD), sample.E.Reach);
                var extent = Mathf.Max(0.1f, Mathf.Max(sample.Radius, outer)) + 0.08f;
                var groups = new Vector4(SignedRadius(sample.A), SignedRadius(sample.B), SignedRadius(sample.C), SignedRadius(sample.D));
                var groupE = SignedRadius(sample.E);
                var buttonWeight = sample.IsButton ? 1f : 0f;
                var sensorWeight = sample.IsSensor ? 1f : 0f;
#if GODOT
                var transform = new Transform2D(Vector2.Right * extent, Vector2.Down * extent, sample.Position);
                _mesh.SetInstanceTransform2D(i, transform);
                _mesh.SetInstanceCustomData(i, new Color(extent, sample.Radius, groupE, buttonWeight + 2 * sensorWeight));
                _groups[i] = groups;
#else
                var target = new Vector2(buttonWeight, sensorWeight);
                for (var corner = 0; corner < 4; corner++)
                {
                    var x = corner == 0 || corner == 3 ? -extent : extent;
                    var y = corner < 2 ? -extent : extent;
                    var vertex = (i * 4) + corner;
                    _vertices[vertex] = new Vector3(sample.Position.x + x, sample.Position.y + y, -1f);
                    _geometry[vertex] = new Vector4(x, y, sample.Radius, groupE);
                    _groups[vertex] = groups;
                    _targets[vertex] = target;
                }
#endif
            }
#if GODOT
            _mesh.VisibleInstanceCount = samples.Length;
            _material.SetShaderParameter("sensor_groups", _groups);
            _renderer.Show();
        }
#else
            var vertexCount = samples.Length * 4;
            var resized = _mesh.vertexCount != vertexCount;
            if (resized)
            {
                _mesh.Clear();
            }
            _mesh.SetVertices(_vertices, 0, vertexCount);
            _mesh.SetUVs(0, _geometry, 0, vertexCount);
            _mesh.SetUVs(1, _groups, 0, vertexCount);
            _mesh.SetUVs(2, _targets, 0, vertexCount);
            if (resized)
            {
                _mesh.SetTriangles(_indices, 0, samples.Length * 6, 0, false);
            }
            // Moving contacts can change the bounds without changing the index buffer.
            _mesh.RecalculateBounds();
            if (!_visible)
            {
                _renderer.enabled = true;
                _visible = true;
            }
        }

        /// <summary>Stops drawing without releasing buffers between gestures.</summary>
        internal void Hide()
        {
            if (_visible && _renderer != null)
            {
                _renderer.enabled = false;
                _visible = false;
            }
        }

        private void OnDestroy()
        {
            Destroy(_mesh);
            Destroy(_material);
        }
#endif
    }
}
