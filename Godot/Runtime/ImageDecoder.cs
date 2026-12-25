#nullable enable
using Godot;
using MajdataPlay.Diagnostics;
using SkiaSharp;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Decodes images with Skia, which reads the same formats as TextureData in the source player.</summary>
    internal static class ImageDecoder
    {
        /// <summary>Decodes an image into straight-alpha pixels. Safe on every thread.</summary>
        /// <param name="data">The encoded image, whose format is detected from its content.</param>
        /// <returns>The pixels owned by the caller, or null after logging an unsupported or damaged image.</returns>
        internal static unsafe Image? Decode(ReadOnlySpan<byte> data)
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
            // TextureData uses the same layout and accepts the readable part of a truncated image.
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            var pixels = new byte[info.BytesSize];
            SKCodecResult result;
            fixed (byte* pointer = pixels)
            {
                result = codec.GetPixels(info, (IntPtr)pointer);
            }
            if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
            {
                MajDebug.LogWarning(nameof(ImageDecoder), $"The image could not be decoded: {result}.");
                return null;
            }
            return Image.CreateFromData(info.Width, info.Height, false, Image.Format.Rgba8, pixels);
        }
    }
}
