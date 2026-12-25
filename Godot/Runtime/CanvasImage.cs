#nullable enable
using Godot;
using MajdataPlay.Rendering;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Maps a QualityUiImage and its two Unity-generated meshes to one Godot canvas item.</summary>
    internal sealed class CanvasImage
    {
        /// <summary>Optional glass material on the source image.</summary>
        private readonly BackdropPanel? _panel;

        /// <summary>Original canvas stacking before changing rendering presets.</summary>
        private readonly int _order;

        /// <summary>Original relative versus absolute canvas order.</summary>
        private readonly bool _relative;

        /// <summary>Original Image rectangle, including the control's live anchors and tint.</summary>
        private readonly Control _image;

        /// <summary>Unity shader name used for theme selection.</summary>
        private readonly string _shader;

        /// <summary>Material originally attached by the scene converter.</summary>
        private readonly Material? _original;

        /// <summary>Unexpanded mesh using the original atlas, loaded only when selected.</summary>
        private MeshTexture? _legacy;

        /// <summary>Extended triangle positions paired with the approved outline atlas.</summary>
        private MeshTexture? _expanded;

        /// <summary>Gets UiOutlineTheme's classification of this authored material.</summary>
        internal bool UsesAlphaCompositing { get; }

        /// <summary>Resolves the Unity material data from a converted control.</summary>
        /// <param name="image">A quality-aware Image in a scene or prefab.</param>
        internal CanvasImage(Control image)
        {
            _image = image;
            _order = image.ZIndex;
            _relative = image.ZAsRelative;
            if (image.HasMeta("backdrop") || image.HasMeta("cover_frame"))
            {
                _panel = new BackdropPanel(image);
            }
            _original = image.Material;
            _shader = image.HasMeta("ui_shader") ? image.GetMeta("ui_shader").AsString() : string.Empty;
            UsesAlphaCompositing = image.HasMeta("ui_alpha") && image.GetMeta("ui_alpha").AsBool();
        }

        /// <summary>Swaps the source atlas and its matching geometry without changing the control rectangle.</summary>
        internal void RefreshOutline()
        {
            if (_image is TextureRect texture && _image.HasMeta("ui_legacy"))
            {
                texture.StretchMode = TextureRect.StretchModeEnum.Scale;
                if (UiOutlineTheme.UsesOutline(this))
                {
                    texture.Texture = _expanded ??= ReadMesh("ui_expanded");
                }
                else
                {
                    texture.Texture = _legacy ??= ReadMesh("ui_legacy");
                }
            }
            RefreshMaterialSelection();
        }

        /// <summary>Publishes a layout change to the panel's screen-space sampling transform.</summary>
        internal void RefreshClip()
        {
            _panel?.UpdateClip();
        }

        /// <summary>Applies changes in the size and opacity of the selected cover's ring.</summary>
        internal void RefreshInlay()
        {
            _panel?.UpdateInlay();
        }

        /// <summary>Restores the original cutout, alpha, rounded or circular material policy.</summary>
        internal void RefreshMaterialSelection()
        {
            if (_panel?.Apply() == true)
            {
                return;
            }
            _image.ZAsRelative = _relative;
            _image.ZIndex = _order;
            var liquidOverride = false;
            if (BackdropCapture.Enabled)
            {
                liquidOverride = BackdropCapture.Liquid && _image.HasMeta("liquid_queue");
                string? stage = null;
                if (liquidOverride)
                {
                    stage = "liquid_queue";
                }
                else if (_image.HasMeta("draw_queue"))
                {
                    stage = "draw_queue";
                }
                else if (_image.HasMeta("before_queue"))
                {
                    stage = "before_queue";
                }
                else if (_image.HasMeta("cover_queue"))
                {
                    stage = "cover_queue";
                }
                if (stage != null)
                {
                    _image.ZAsRelative = false;
                    _image.ZIndex = _image.GetMeta(stage).AsInt32() - BackdropCapture.TransparentQueue;
                }
            }
            if (_shader.Length == 0 || _image.Material is ShaderMaterial { Shader.ResourcePath: "res://Runtime/ImageFill.gdshader" })
            {
                return;
            }
            var mode = UiOutlineTheme.Mode;
            var msaa = _image.GetViewport().Msaa2D != Viewport.Msaa.Disabled;
            ShaderMaterial? material = null;
            switch (_shader)
            {
                case "Maj/UI/Rounded Rect":
                    material = Bind("RoundedRect");
                    material.SetShaderParameter("opaque", mode == UiOutlineMode.None);
                    break;
                case "Maj/UI/List/CoverShader":
                    material = Bind("UiCover");
                    material.SetShaderParameter("smooth_cover", liquidOverride || mode == UiOutlineMode.All);
                    material.SetShaderParameter("msaa", msaa);
                    break;
                case "Maj/UI/CircleMaskWithOutlineShadow":
                    material = Bind("CircleOutlineShadow");
                    break;
                case "Maj/UI/BlurCircleFade_Gaussian_Fixed":
                    material = Bind("BlurCircleFade");
                    break;
                case "Maj/Common/Opaque" when !liquidOverride && mode != UiOutlineMode.All && !msaa:
                    material = Bind("UiCutoff");
                    break;
                default:
                    if (mode == UiOutlineMode.None && UsesAlphaCompositing)
                    {
                        material = Bind("UiCutoff");
                        material.SetShaderParameter("atlas_cutoff", true);
                    }
                    break;
            }
            _image.Material = material ?? _original;
        }

        /// <summary>Applies the shader parameters read from the exact material on this Unity instance.</summary>
        /// <param name="name">Translated canvas shader under Runtime.</param>
        /// <returns>A material for this component's parameters.</returns>
        private ShaderMaterial Bind(string name)
        {
            var material = new ShaderMaterial { Shader = GD.Load<Shader>($"res://Runtime/{name}.gdshader") };
            if (_image.HasMeta("ui_parameters"))
            {
                foreach (var entry in _image.GetMeta("ui_parameters").AsGodotDictionary())
                {
                    material.SetShaderParameter(entry.Key.AsString(), entry.Value);
                }
            }
            return material;
        }

        /// <summary>Reuses triangle order, positions and UVs from UiAtlasMeshGenerator.Populate.</summary>
        /// <param name="key">Exported triangle stream for the requested outline mode.</param>
        /// <returns>A normalized texture whose mesh is scaled by the original TextureRect.</returns>
        /// <exception cref="InvalidOperationException">The atlas size cannot address the original UVs.</exception>
        private MeshTexture ReadMesh(string key)
        {
            var atlas = _image.GetMeta(key + "_atlas").As<Texture2D>();
            if (atlas.GetWidth() != 4096 || atlas.GetHeight() != 4096)
            {
                throw new InvalidOperationException("Import both UI atlases at the 4096 pixel Unity texture limit.");
            }
            var vertices = _image.GetMeta(key).AsVector4Array();
            var points = new Vector2[vertices.Length];
            var coordinates = new Vector2[vertices.Length];
            for (var i = 0; i < vertices.Length; i++)
            {
                var vertex = vertices[i];
                points[i] = new Vector2(vertex.X, vertex.Y);
                coordinates[i] = new Vector2(vertex.Z, vertex.W);
            }
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = points;
            arrays[(int)Mesh.ArrayType.TexUV] = coordinates;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return new MeshTexture
            {
                BaseTexture = atlas,
                Mesh = mesh,
                ImageSize = Vector2.One
            };
        }
    }
}
