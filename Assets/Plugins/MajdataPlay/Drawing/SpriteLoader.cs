using Cysharp.Threading.Tasks;
using MajdataPlay.Buffers;
using MajdataPlay.IO.Storage;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
#nullable enable
namespace MajdataPlay.Drawing
{
    /// <summary>
    /// Loads encoded images (PNG, JPEG, WebP, ...) into full-rect sprites that own their texture. A failed load logs an
    /// error and returns <see cref="EmptySprite"/>.
    /// </summary>
    public static class SpriteLoader
    {
        /// <summary>
        /// The most bytes one read requests. Streams without native-memory support, such as Mono's FileStream, read
        /// through a managed array of the requested size, so this keeps that array pooled instead of as large as the file.
        /// </summary>
        private const int READ_CHUNK_SIZE = 128 * 1024;

        /// <summary>
        /// Holds the shared empty sprite, created on first use.
        /// </summary>
        static Sprite? _emptySprite;

        /// <summary>
        /// Gets the shared transparent one-pixel sprite that failed loads return. Callers must not destroy it. Access it
        /// on the main thread.
        /// </summary>
        public static Sprite EmptySprite
        {
            get
            {
                if (_emptySprite != null)
                {
                    return _emptySprite;
                }

                var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false)
                {
                    name = "EmptySpriteTexture",
                    hideFlags = HideFlags.HideAndDontSave
                };
                texture.SetPixel(0, 0, Color.clear);
                texture.Apply();

                _emptySprite = Sprite.Create(texture,
                                             new Rect(0, 0, 1, 1),
                                             new Vector2(0.5f, 0.5f),
                                             100,
                                             0,
                                             SpriteMeshType.FullRect);
                _emptySprite.name = "EmptySprite";
                _emptySprite.hideFlags = HideFlags.HideAndDontSave;
                return _emptySprite;
            }
        }

        /// <summary>
        /// Loads an image file on the calling thread, which must be the main thread. Prefer
        /// <see cref="LoadFromFileAsync"/> to keep reading and decoding off it.
        /// </summary>
        /// <param name="filePath">The file location.</param>
        /// <param name="markNonReadable">Whether to release the texture's CPU copy after upload.</param>
        /// <returns>The sprite, or <see cref="EmptySprite"/> when the file is missing or loading failed.</returns>
        public static Sprite LoadFromFile(string filePath, bool markNonReadable = true)
        {
            return LoadFromFileWithBorder(filePath, Vector4.zero, markNonReadable);
        }

        /// <summary>
        /// Loads an image file with a nine-slice border on the calling thread, which must be the main thread. Prefer
        /// <see cref="LoadFromFileWithBorderAsync"/> to keep reading and decoding off it.
        /// </summary>
        /// <param name="filePath">The file location.</param>
        /// <param name="border">The left, bottom, right and top border in pixels.</param>
        /// <param name="markNonReadable">Whether to release the texture's CPU copy after upload.</param>
        /// <returns>The sprite, or <see cref="EmptySprite"/> when the file is missing or loading failed.</returns>
        public static Sprite LoadFromFileWithBorder(string filePath, Vector4 border, bool markNonReadable = true)
        {
            var file = FileSystem.File.Open(filePath);
            if (!file.Exists)
            {
                return EmptySprite;
            }
            try
            {
                if (file.Entry?.Length is not long length)
                {
                    return LoadFromMemoryWithBorder(file.ReadAllBytes(), border, markNonReadable);
                }
                using var buffer = new NativeArray<byte>(checked((int)length), Allocator.Temp);
                using var fileStream = file.OpenRead();
                var remaining = buffer.AsSpan();
                while (!remaining.IsEmpty)
                {
                    var read = fileStream.Read(remaining.Slice(0, Math.Min(remaining.Length, READ_CHUNK_SIZE)));
                    if (read == 0)
                    {
                        throw new EndOfStreamException("The sprite file ended before its reported length.");
                    }
                    remaining = remaining.Slice(read);
                }

                return LoadFromMemoryWithBorder(buffer.AsReadOnlySpan(), border, markNonReadable);
            }
            catch (Exception e)
            {
                Debug.LogError($"Failed to load sprite from file: {filePath}\nException: {e}");
                return EmptySprite;
            }
        }

        /// <summary>
        /// Loads encoded image bytes on the calling thread, which must be the main thread. Prefer
        /// <see cref="LoadFromMemoryAsync"/> to keep decoding off it.
        /// </summary>
        /// <param name="data">The encoded image bytes.</param>
        /// <param name="markNonReadable">Whether to release the texture's CPU copy after upload.</param>
        /// <returns>The sprite, or <see cref="EmptySprite"/> when loading failed.</returns>
        public static Sprite LoadFromMemory(ReadOnlySpan<byte> data, bool markNonReadable = true)
        {
            return LoadFromMemoryWithBorder(data, Vector4.zero, markNonReadable);
        }

        /// <summary>
        /// Loads encoded image bytes with a nine-slice border on the calling thread, which must be the main thread. Prefer
        /// <see cref="LoadFromMemoryWithBorderAsync"/> to keep decoding off it.
        /// </summary>
        /// <param name="data">The encoded image bytes.</param>
        /// <param name="border">The left, bottom, right and top border in pixels.</param>
        /// <param name="markNonReadable">Whether to release the texture's CPU copy after upload.</param>
        /// <returns>The sprite, or <see cref="EmptySprite"/> when loading failed.</returns>
        public static Sprite LoadFromMemoryWithBorder(ReadOnlySpan<byte> data, Vector4 border, bool markNonReadable = true)
        {
            try
            {
                var texture = TextureLoader.LoadFromMemory(data, markNonReadable);

                return CreateSprite(texture, border);
            }
            catch (Exception e)
            {
                Debug.LogError($"Failed to load sprite from memory\nException: {e}");
                return EmptySprite;
            }
        }

        /// <summary>
        /// Loads an image file, reading and decoding it off the main thread.
        /// </summary>
        /// <param name="filePath">The file location.</param>
        /// <param name="markNonReadable">Whether to release the texture's CPU copy after upload.</param>
        /// <param name="token">Cancels the load before the texture is created; a canceled load logs nothing.</param>
        /// <returns>
        /// A task returning the sprite, or <see cref="EmptySprite"/> when the file is missing, loading failed or
        /// <paramref name="token"/> was canceled. Use the sprite on the main thread only.
        /// </returns>
        public static Task<Sprite> LoadFromFileAsync(string filePath, bool markNonReadable = true, CancellationToken token = default)
        {
            return LoadFromFileWithBorderAsync(filePath, Vector4.zero, markNonReadable, token);
        }

        /// <summary>
        /// Loads an image file with a nine-slice border, reading and decoding it off the main thread.
        /// </summary>
        /// <param name="filePath">The file location.</param>
        /// <param name="border">The left, bottom, right and top border in pixels.</param>
        /// <param name="markNonReadable">Whether to release the texture's CPU copy after upload.</param>
        /// <param name="token">Cancels the load before the texture is created; a canceled load logs nothing.</param>
        /// <returns>
        /// A task returning the sprite, or <see cref="EmptySprite"/> when the file is missing, loading failed or
        /// <paramref name="token"/> was canceled. Use the sprite on the main thread only.
        /// </returns>
        public static async Task<Sprite> LoadFromFileWithBorderAsync(string filePath,
                                                                     Vector4 border,
                                                                     bool markNonReadable = true,
                                                                     CancellationToken token = default)
        {
            if (PlayerLoopHelper.IsMainThread)
            {
                // Querying and opening a file blocks, notably through Android's document providers.
                await UniTask.SwitchToThreadPool();
            }
            var file = FileSystem.File.Open(filePath);
            var entry = file.Entry;
            if (entry is not { IsDirectory: false })
            {
                await UniTask.SwitchToMainThread();
                return EmptySprite;
            }
            try
            {
                if (entry.Length is not long length)
                {
                    var bytes = await file.ReadAllBytesAsync(token);
                    return await LoadAsync(bytes, border, markNonReadable, token);
                }
                using var buffer = new NativeArray<byte>(checked((int)length), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                var bufferMemory = buffer.AsMemory();
                using (var fileStream = file.OpenRead())
                {
                    await FillAsync(fileStream, bufferMemory, token);
                }

                return await LoadAsync(bufferMemory, border, markNonReadable, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                await UniTask.SwitchToMainThread();
                return EmptySprite;
            }
            catch (Exception e)
            {
                Debug.LogError($"Failed to load sprite from file: {filePath}\nException: {e}");
                await UniTask.SwitchToMainThread();
                return EmptySprite;
            }
        }

        /// <summary>
        /// Loads encoded image bytes, decoding them off the main thread.
        /// </summary>
        /// <param name="buffer">The encoded image bytes; they must stay valid until the task completes.</param>
        /// <param name="markNonReadable">Whether to release the texture's CPU copy after upload.</param>
        /// <param name="token">Cancels the load before the texture is created; a canceled load logs nothing.</param>
        /// <returns>
        /// A task returning the sprite, or <see cref="EmptySprite"/> when loading failed or <paramref name="token"/> was
        /// canceled. Use the sprite on the main thread only.
        /// </returns>
        public static Task<Sprite> LoadFromMemoryAsync(ReadOnlyMemory<byte> buffer,
                                                       bool markNonReadable = true,
                                                       CancellationToken token = default)
        {
            return LoadFromMemoryWithBorderAsync(buffer, Vector4.zero, markNonReadable, token);
        }

        /// <summary>
        /// Loads encoded image bytes with a nine-slice border, decoding them off the main thread.
        /// </summary>
        /// <param name="dataMemory">The encoded image bytes; they must stay valid until the task completes.</param>
        /// <param name="border">The left, bottom, right and top border in pixels.</param>
        /// <param name="markNonReadable">Whether to release the texture's CPU copy after upload.</param>
        /// <param name="token">Cancels the load before the texture is created; a canceled load logs nothing.</param>
        /// <returns>
        /// A task returning the sprite, or <see cref="EmptySprite"/> when loading failed or <paramref name="token"/> was
        /// canceled. Use the sprite on the main thread only.
        /// </returns>
        public static async Task<Sprite> LoadFromMemoryWithBorderAsync(ReadOnlyMemory<byte> dataMemory,
                                                                       Vector4 border,
                                                                       bool markNonReadable = true,
                                                                       CancellationToken token = default)
        {
            return await LoadAsync(dataMemory, border, markNonReadable, token);
        }

        /// <summary>
        /// Implements the asynchronous loaders, normally creating the sprite in the same main-thread continuation that
        /// uploaded its texture.
        /// </summary>
        /// <param name="dataMemory">The encoded image bytes; they must stay valid until the task completes.</param>
        /// <param name="border">The left, bottom, right and top border in pixels.</param>
        /// <param name="markNonReadable">Whether to release the texture's CPU copy after upload.</param>
        /// <param name="token">Cancels the load before the texture is created.</param>
        /// <returns>A task returning the sprite or <see cref="EmptySprite"/>.</returns>
        private static async UniTask<Sprite> LoadAsync(ReadOnlyMemory<byte> dataMemory,
                                                       Vector4 border,
                                                       bool markNonReadable,
                                                       CancellationToken token)
        {
            try
            {
                // Continue right after the upload; by default a worker's await would return to the worker first.
                var texture = await TextureLoader.LoadAsync(dataMemory, markNonReadable, true, token)
                                                 .ConfigureAwait(UniTaskContinuationContext.MainThread);
                // An await that starts after the upload has already finished continues on the awaiting thread instead.
                await UniTask.SwitchToMainThread();

                return CreateSprite(texture, border);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                await UniTask.SwitchToMainThread();
                return EmptySprite;
            }
            catch (Exception e)
            {
                Debug.LogError($"Failed to load sprite from memory\nException: {e}");
                await UniTask.SwitchToMainThread();
                return EmptySprite;
            }
        }

        /// <summary>
        /// Reads a stream until a buffer is full.
        /// </summary>
        /// <param name="stream">The stream to read.</param>
        /// <param name="buffer">The buffer to fill.</param>
        /// <param name="token">Cancels reading.</param>
        /// <returns>A task completing when the buffer is full.</returns>
        /// <exception cref="EndOfStreamException">The stream ended before the buffer was full.</exception>
        /// <exception cref="IOException">Reading failed.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was canceled.</exception>
        private static async UniTask FillAsync(Stream stream, Memory<byte> buffer, CancellationToken token)
        {
            while (!buffer.IsEmpty)
            {
                var chunk = buffer.Slice(0, Math.Min(buffer.Length, READ_CHUNK_SIZE));
                var read = await stream.ReadAsync(chunk, token);
                if (read == 0)
                {
                    throw new EndOfStreamException("The sprite file ended before its reported length.");
                }
                buffer = buffer.Slice(read);
            }
        }

        /// <summary>
        /// Creates a centered full-rect sprite covering a texture. Call on the main thread.
        /// </summary>
        /// <param name="texture">The texture, which the sprite's owner must destroy with the sprite.</param>
        /// <param name="border">The left, bottom, right and top border in pixels.</param>
        /// <returns>The sprite.</returns>
        private static Sprite CreateSprite(Texture2D texture, Vector4 border)
        {
            return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100, 1,
                SpriteMeshType.FullRect, border);
        }
    }
}
