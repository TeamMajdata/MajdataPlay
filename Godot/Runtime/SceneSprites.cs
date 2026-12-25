#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Provides the plain pictures shared by the converted scenes.</summary>
    internal static class SceneSprites
    {
        /// <summary>Caches the texture of <see cref="White"/>.</summary>
        private static ImageTexture? _white;

        /// <summary>Caches the texture of <see cref="Black"/>.</summary>
        private static ImageTexture? _black;

        /// <summary>Gets the texture which Unity draws in the color of an Image or RawImage without a picture.</summary>
        internal static Texture2D White => _white ??= Create(Colors.White);

        /// <summary>Gets an opaque black surface.</summary>
        internal static Texture2D Black => _black ??= Create(Colors.Black);

        /// <summary>Gets the stand-in for the artwork which the source shows for a song without a cover.</summary>
        /// <remarks>
        /// The source artwork is Assets/Sprites/dummy.png. It is not staged until its license is confirmed, and this
        /// property is the only place to change afterwards.
        /// </remarks>
        internal static Texture2D EmptySongCover => Black;

        /// <summary>Releases the textures when the player closes.</summary>
        internal static void Release()
        {
            _white?.Dispose();
            _white = null;
            _black?.Dispose();
            _black = null;
        }

        /// <summary>Creates a texture of one pixel, which every rectangle stretches.</summary>
        /// <param name="color">The color of the pixel.</param>
        /// <returns>The new texture.</returns>
        private static ImageTexture Create(Color color)
        {
            using var pixel = Image.CreateEmpty(1, 1, false, Image.Format.Rgb8);
            pixel.SetPixel(0, 0, color);
            return ImageTexture.CreateFromImage(pixel);
        }
    }
}
