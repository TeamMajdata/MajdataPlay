#nullable enable
using Godot;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Loads the existing UiGlassOpticsAtlas tiles without changing channel encoding or texture orientation.</summary>
    internal static class PanelOptics
    {
        /// <summary>Original linear four-channel distance atlas.</summary>
        private static ImageTexture? _distance;

        /// <summary>Original two-channel half-float displacement profile.</summary>
        private static ImageTexture? _profile;

        /// <summary>Binds the stored contour or native rounded rectangle and the fixed lens profile.</summary>
        /// <param name="material">The panel's converted PvGlass material.</param>
        /// <param name="hasContour">The source atlas contained a verified tile for this sprite.</param>
        internal static void Bind(ShaderMaterial material, bool hasContour)
        {
            _profile ??= Read("GlassProfile", 256, 1, Image.Format.Rgh);
            if (hasContour)
            {
                _distance ??= Read("GlassDistance", 4096, 2048, Image.Format.Rgba8);
                material.SetShaderParameter("_LiquidContourTex", _distance);
            }
            var width = (float)_profile.GetWidth();
            material.SetShaderParameter("_LiquidProfileTex", _profile);
            material.SetShaderParameter("_LiquidProfileUV", new Vector4((width - 1f) / width, 0.5f / width, 0f, 0f));
            material.SetShaderParameter("_LiquidProfileReady", 1f);
            material.SetShaderParameter("_LiquidContourReady", hasContour ? 1f : 0f);
            material.SetShaderParameter("_LiquidNativeContourReady", hasContour ? 0f : 1f);
            material.SetShaderParameter("_LiquidRefractionReady", 1f);
        }

        /// <summary>Releases the shared atlas after its last scene has retired.</summary>
        internal static void Release()
        {
            _distance?.Dispose();
            _distance = null;
            _profile?.Dispose();
            _profile = null;
        }

        /// <summary>Unpacks the original raw rows from the Godot project pack.</summary>
        /// <param name="name">Texture name assigned during conversion.</param>
        /// <param name="width">Pixel width from the source texture descriptor.</param>
        /// <param name="height">Pixel height from the source texture descriptor.</param>
        /// <param name="format">The corresponding lossless Godot image format.</param>
        /// <returns>A linear, single-level image texture.</returns>
        /// <exception cref="InvalidOperationException">The data does not match the original texture format.</exception>
        private static ImageTexture Read(string name, int width, int height, Image.Format format)
        {
            var bytes = FileAccess.GetFileAsBytes($"res://Assets/Rendering/UI/{name}.bytes");
            var size = width * height * 4;
            var pixels = GD.Decompress(bytes, size, FileAccess.CompressionMode.Deflate);
            if (pixels.Length != size)
            {
                throw new InvalidOperationException($"Unexpected glass atlas data for {name}.");
            }
            using var image = Image.CreateFromData(width, height, false, format, pixels);
            return ImageTexture.CreateFromImage(image);
        }
    }
}
