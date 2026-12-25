#nullable enable
using Godot;
using SkiaSharp;
using System;

namespace MajdataPlay.Drawing
{
    /// <summary>Transfers the original Skia chart renderer's pixels into Godot without changing its geometry.</summary>
    internal static class SkiaTexture
    {
        /// <summary>Converts the chart palette to an eight-bit Skia color.</summary>
        /// <param name="color">Color supplied by the original analyzer.</param>
        /// <returns>The matching color in Skia channel order.</returns>
        internal static SKColor ToSkColor(this Color color)
        {
            return new SKColor((byte)color.R8, (byte)color.G8, (byte)color.B8, (byte)color.A8);
        }

        /// <summary>Copies an existing surface into a straight-alpha texture with mipmaps.</summary>
        /// <param name="surface">Completed graph from the shared chart analyzer.</param>
        /// <param name="info">Unity display rectangle in pixels.</param>
        /// <returns>The texture for the exported raw image.</returns>
        /// <exception cref="InvalidOperationException">Skia could not provide the pixel data.</exception>
        internal static unsafe Texture2D ToTexture2D(this SKSurface surface, SKImageInfo info)
        {
            var target = new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            var pixels = new byte[target.BytesSize];
            fixed (byte* pointer = pixels)
            {
                if (!surface.ReadPixels(target, (IntPtr)pointer, target.RowBytes, 0, 0))
                {
                    throw new InvalidOperationException("Cannot read chart surface.");
                }
            }
            using var image = Image.CreateFromData(info.Width, info.Height, false, Image.Format.Rgba8, pixels);
            image.GenerateMipmaps();
            return ImageTexture.CreateFromImage(image);
        }
    }
}
