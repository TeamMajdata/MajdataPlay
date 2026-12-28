using Cysharp.Threading.Tasks;
using SkiaSharp;
using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Drawing
{
    /// <summary>
    /// Owns the decoded pixels of one texture as straight-alpha RGBA32 in native memory. Creating it calls no Unity API,
    /// so decoding and conversion can run on any thread; only <see cref="ToTexture2D"/> and
    /// <see cref="ToTexture2DAsync"/> need the main thread.
    /// </summary>
    /// <remarks>
    /// Instances are not thread-safe: hand one to the main thread only after the creating thread is done with it.
    /// </remarks>
    public sealed class TextureData : IDisposable
    {
        /// <summary>
        /// The size of one RGBA32 pixel.
        /// </summary>
        const int BYTES_PER_PIXEL = 4;

        /// <summary>
        /// Holds the pixels in Skia's top-down row order without row padding. <see cref="TextureLevelsJob"/> flips them
        /// and builds the mipmap chain in the texture's own memory, so no second copy is kept here.
        /// </summary>
        NativeArray<uint> _pixels;

        /// <summary>
        /// Holds whether the native storage has been released.
        /// </summary>
        bool _disposed;

        /// <summary>
        /// Gets the width of the base level in pixels.
        /// </summary>
        public int Width { get; }

        /// <summary>
        /// Gets the height of the base level in pixels.
        /// </summary>
        public int Height { get; }

        /// <summary>
        /// Gets the number of levels the texture gets, including the base level.
        /// </summary>
        public int MipCount { get; }

        /// <summary>
        /// Gets whether a full mipmap chain was requested. A 1x1 image has a chain of one level.
        /// </summary>
        public bool HasMipChain { get; }

        /// <summary>
        /// Gets the Skia description of <see cref="_pixels"/>: straight alpha and no colour-space conversion, as
        /// <see cref="DecodedImage"/> does.
        /// </summary>
        private SKImageInfo PixelInfo => new(Width, Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);

        /// <summary>
        /// Allocates uninitialized storage for an image.
        /// </summary>
        /// <param name="width">The base level width.</param>
        /// <param name="height">The base level height.</param>
        /// <param name="generateMipmaps">Whether the texture gets a full mipmap chain.</param>
        /// <exception cref="ArgumentOutOfRangeException">The texture does not fit in one buffer.</exception>
        TextureData(int width, int height, bool generateMipmaps)
        {
            Width = width;
            Height = height;
            HasMipChain = generateMipmaps;
            MipCount = generateMipmaps ? ComputeMipCount(width, height) : 1;
            var totalBytes = ComputeTotalBytes(width, height, MipCount);
            if (totalBytes > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(width), $"A {width}x{height} texture does not fit in one buffer.");
            }
            _pixels = new NativeArray<uint>(width * height, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        /// <summary>
        /// Decodes an encoded image (PNG, JPEG, WebP, ...) straight into RGBA32. Safe to call off the main thread.
        /// </summary>
        /// <param name="encoded">The encoded image bytes.</param>
        /// <param name="generateMipmaps">Whether the texture gets a full box-filtered mipmap chain.</param>
        /// <returns>The decoded pixels, owned by the caller.</returns>
        /// <exception cref="ArgumentException">The bytes are empty, not a supported image or corrupt.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The image does not fit in one buffer.</exception>
        public static unsafe TextureData Decode(ReadOnlySpan<byte> encoded, bool generateMipmaps)
        {
            if (encoded.IsEmpty)
            {
                throw new ArgumentException("The encoded image is empty.", nameof(encoded));
            }
            // Skia borrows the pinned bytes instead of copying them; the codec and its data are disposed before unpinning.
            fixed (byte* bytes = encoded)
            {
                // SKCodec skips SkiaSharp's handle registry, so only this SKData takes its lock.
                using var data = SKData.Create((IntPtr)bytes, encoded.Length);
                using var codec = SKCodec.Create(data) ?? throw new ArgumentException("The data is not an image format Skia can decode.", nameof(encoded));
                var codecInfo = codec.Info;
                ThrowIfInvalidSize(codecInfo.Width, codecInfo.Height, nameof(encoded));
                var decoded = new TextureData(codecInfo.Width, codecInfo.Height, generateMipmaps);
                try
                {
                    var result = codec.GetPixels(decoded.PixelInfo, decoded.GetPixelPointer());
                    if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
                    {
                        throw new ArgumentException($"The image could not be decoded: {result}.", nameof(encoded));
                    }
                    return decoded;
                }
                catch
                {
                    decoded.Dispose();
                    throw;
                }
            }
        }

        /// <summary>
        /// Converts a bitmap to RGBA32. Safe to call off the main thread as long as no other thread uses the bitmap.
        /// </summary>
        /// <remarks>
        /// RGBA8888 bitmaps with straight or no alpha are copied directly. Other layouts are converted by Skia, which
        /// needs a pixmap registered in SkiaSharp's handle registry.
        /// </remarks>
        /// <param name="bitmap">The source bitmap in Skia's top-down row order.</param>
        /// <param name="generateMipmaps">Whether the texture gets a full box-filtered mipmap chain.</param>
        /// <returns>The converted pixels, owned by the caller.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="bitmap"/> is null.</exception>
        /// <exception cref="ArgumentException">The bitmap is empty, has no pixels or cannot be converted.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The image does not fit in one buffer.</exception>
        public static TextureData FromBitmap(SKBitmap bitmap, bool generateMipmaps)
        {
            if (bitmap is null)
            {
                throw new ArgumentNullException(nameof(bitmap));
            }
            ThrowIfInvalidSize(bitmap.Width, bitmap.Height, nameof(bitmap));
            var converted = new TextureData(bitmap.Width, bitmap.Height, generateMipmaps);
            try
            {
                if (bitmap.ColorType == SKColorType.Rgba8888 && bitmap.AlphaType is SKAlphaType.Unpremul or SKAlphaType.Opaque)
                {
                    converted.CopyRows(bitmap.GetPixelSpan(), bitmap.RowBytes);
                    return converted;
                }

                using var source = bitmap.PeekPixels() ?? throw new ArgumentException("The bitmap has no pixels.", nameof(bitmap));
                var info = converted.PixelInfo;
                if (!source.ReadPixels(info, converted.GetPixelPointer(), info.RowBytes))
                {
                    throw new ArgumentException($"A {bitmap.ColorType} bitmap cannot be converted to RGBA32.", nameof(bitmap));
                }
                return converted;
            }
            catch
            {
                converted.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Creates a clamped RGBA32 texture from the pixels, trilinear when it has a mipmap chain and bilinear otherwise.
        /// Builds the levels on the calling thread, which must be the main thread; prefer <see cref="ToTexture2DAsync"/>
        /// to keep that work off it.
        /// </summary>
        /// <param name="markNonReadable">Whether to release the texture's CPU copy after upload.</param>
        /// <returns>The uploaded texture.</returns>
        /// <exception cref="ObjectDisposedException">The data has been disposed.</exception>
        /// <exception cref="InvalidOperationException">Unity created a different number of levels than expected.</exception>
        public Texture2D ToTexture2D(bool markNonReadable)
        {
            ThrowIfDisposed();
            var texture = CreateTexture();
            try
            {
                CreateLevelsJob(texture).Run();
                texture.Apply(false, markNonReadable);
                return texture;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(texture);
                throw;
            }
        }

        /// <summary>
        /// Creates the same texture as <see cref="ToTexture2D"/>, but builds its levels on a job worker, so the main thread
        /// only creates and uploads the texture. Call on the main thread, and keep this instance alive until the task
        /// completes.
        /// </summary>
        /// <param name="markNonReadable">Whether to release the texture's CPU copy after upload.</param>
        /// <returns>A task returning the uploaded texture; it completes on the main thread, usually by the next frame.</returns>
        /// <exception cref="ObjectDisposedException">The data has been disposed.</exception>
        /// <exception cref="InvalidOperationException">Unity created a different number of levels than expected.</exception>
        public async UniTask<Texture2D> ToTexture2DAsync(bool markNonReadable)
        {
            ThrowIfDisposed();
            var texture = CreateTexture();
            try
            {
                var handle = CreateLevelsJob(texture).Schedule();
                JobHandle.ScheduleBatchedJobs();
                // The player loop polls the handle, so this never blocks and keeps the texture reachable for asset unloads.
                await handle;
                texture.Apply(false, markNonReadable);
                return texture;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(texture);
                throw;
            }
        }

        /// <summary>
        /// Releases the native storage. Safe to call more than once and from any thread.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _pixels.Dispose();
        }

        /// <summary>
        /// Computes the number of levels in a full mipmap chain, the same way Unity sizes one.
        /// </summary>
        /// <param name="width">The base level width.</param>
        /// <param name="height">The base level height.</param>
        /// <returns>The number of levels down to 1x1, including the base level.</returns>
        internal static int ComputeMipCount(int width, int height)
        {
            var count = 1;
            while (width > 1 || height > 1)
            {
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
                count++;
            }

            return count;
        }

        /// <summary>
        /// Computes the bytes of the base level and the following levels.
        /// </summary>
        /// <param name="width">The base level width.</param>
        /// <param name="height">The base level height.</param>
        /// <param name="mipCount">The number of levels, including the base level.</param>
        /// <returns>The total byte count.</returns>
        static long ComputeTotalBytes(int width, int height, int mipCount)
        {
            long total = 0;
            for (var mip = 0; mip < mipCount; mip++)
            {
                total += (long)width * height * BYTES_PER_PIXEL;
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
            }

            return total;
        }

        /// <summary>
        /// Gets the address of the first pixel for Skia to write to.
        /// </summary>
        /// <returns>The address, valid until this instance is disposed.</returns>
        private unsafe IntPtr GetPixelPointer()
        {
            return (IntPtr)_pixels.GetUnsafePtr();
        }

        /// <summary>
        /// Copies top-down RGBA32 rows into the storage, dropping any row padding.
        /// </summary>
        /// <param name="source">The source pixels.</param>
        /// <param name="rowBytes">The bytes per source row, which may include padding.</param>
        /// <exception cref="ArgumentException">The source holds fewer rows than <see cref="Height"/>.</exception>
        private void CopyRows(ReadOnlySpan<byte> source, int rowBytes)
        {
            var packedRowBytes = Width * BYTES_PER_PIXEL;
            if (rowBytes < packedRowBytes || source.Length < ((long)rowBytes * (Height - 1)) + packedRowBytes)
            {
                throw new ArgumentException("The bitmap has no pixels or fewer rows than its height.", nameof(source));
            }
            var destination = MemoryMarshal.AsBytes(_pixels.AsSpan());
            for (var y = 0; y < Height; y++)
            {
                source.Slice(y * rowBytes, packedRowBytes)
                      .CopyTo(destination.Slice(y * packedRowBytes, packedRowBytes));
            }
        }

        /// <summary>
        /// Creates the texture without initializing or uploading its levels, which <see cref="TextureLevelsJob"/> writes.
        /// </summary>
        /// <returns>The readable texture.</returns>
        private Texture2D CreateTexture()
        {
            return new Texture2D(Width, Height, TextureFormat.RGBA32, MipCount, false, true)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = HasMipChain ? FilterMode.Trilinear : FilterMode.Bilinear
            };
        }

        /// <summary>
        /// Creates the job that writes every level into a texture's memory.
        /// </summary>
        /// <param name="texture">The texture made by <see cref="CreateTexture"/>.</param>
        /// <returns>The job, which must complete before the texture is uploaded or this instance is disposed.</returns>
        /// <exception cref="InvalidOperationException">Unity created a different number of levels than expected.</exception>
        private TextureLevelsJob CreateLevelsJob(Texture2D texture)
        {
            var levels = texture.GetRawTextureData<uint>();
            // The job writes through pointers, so the texture memory must have exactly the expected size.
            if ((long)levels.Length * BYTES_PER_PIXEL != ComputeTotalBytes(Width, Height, MipCount))
            {
                throw new InvalidOperationException($"Unity created {texture.mipmapCount} levels for a {Width}x{Height} texture; {MipCount} were expected.");
            }

            return new TextureLevelsJob
            {
                Source = _pixels,
                Levels = levels,
                Width = Width,
                Height = Height,
                MipCount = MipCount
            };
        }

        /// <summary>
        /// Validates image dimensions.
        /// </summary>
        /// <param name="width">The width in pixels.</param>
        /// <param name="height">The height in pixels.</param>
        /// <param name="paramName">The parameter the dimensions come from.</param>
        /// <exception cref="ArgumentException">A dimension is not positive.</exception>
        static void ThrowIfInvalidSize(int width, int height, string paramName)
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentException($"The image size {width}x{height} is not positive.", paramName);
            }
        }

        /// <summary>
        /// Throws if the native storage has been released.
        /// </summary>
        /// <exception cref="ObjectDisposedException">The data has been disposed.</exception>
        void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(TextureData));
            }
        }
    }
}
