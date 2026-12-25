#nullable enable
using Godot;
using MajdataPlay.Diagnostics;
using MajdataPlay.Drawing;
using SkiaSharp;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Passes images which are not skin files to the original decoder.</summary>
    internal static class ImageDecoder
    {
        /// <summary>Decodes an image into straight-alpha pixels with mipmaps, like TextureLoader. Safe on every thread.</summary>
        /// <param name="data">The encoded image, whose format is detected from its content.</param>
        /// <returns>The pixels owned by the caller, or null after logging an unsupported or damaged image.</returns>
        internal static Image? Decode(ReadOnlySpan<byte> data)
        {
            if (data.IsEmpty)
            {
                MajDebug.LogWarning(nameof(ImageDecoder), "The encoded image is empty.");
                return null;
            }
            using var source = SKData.CreateCopy(data);
            using var codec = SKCodec.Create(source);
            if (codec == null)
            {
                MajDebug.LogWarning(nameof(ImageDecoder), "The data is not an image format which Skia can decode.");
                return null;
            }
            using var pixels = DecodedImage.Decode(codec);
            if (pixels == null)
            {
                MajDebug.LogWarning(nameof(ImageDecoder), "The image is damaged or too large.");
                return null;
            }
            var image = pixels.ToImage();
            image.GenerateMipmaps();
            return image;
        }
    }
}
