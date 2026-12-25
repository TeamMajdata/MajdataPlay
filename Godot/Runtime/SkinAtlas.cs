#nullable enable
using Godot;
using MajdataPlay.Diagnostics;
using MajdataPlay.Drawing;
using MajdataPlay.IO.Storage;
using MajdataPlay.Rendering;
using MajdataPlay.Scenes.Game.Notes.Skins;
using System;
using System.Collections.Generic;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Maps the Unity skin's sprite assignments and packing layout to one Godot texture.</summary>
    internal sealed class SkinAtlas
    {
        /// <summary>The selected storage directory, the only place searched.</summary>
        private readonly StorageDirectory _source;

        /// <summary>Encoded images and sprite assignments supplied by CustomSkin.</summary>
        private readonly List<(string Name, EncodedImage Image, Action<Texture2D?> Assign, Vector4 Border)> _sources = new();

        /// <summary>Image header sizes in the original registration order.</summary>
        private readonly List<(int Width, int Height)> _sizes = new();

        /// <summary>Regions shared by the gameplay and judgment renderers.</summary>
        private readonly Dictionary<string, Texture2D> _textures = new(StringComparer.Ordinal);

        /// <summary>Gets the ratio of the packed to the source sprites, below one when they exceed the texture limit.</summary>
        internal float Scale { get; private set; } = 1f;

        /// <summary>Opens the selected skin.</summary>
        /// <param name="source">The skin chosen by the shared manager.</param>
        internal SkinAtlas(StorageDirectory source)
        {
            _source = source;
        }

        /// <summary>Looks up a sprite registered by the original skin manifest.</summary>
        /// <param name="name">Case-sensitive relative asset path.</param>
        /// <returns>The atlas region or null if no matching image exists.</returns>
        internal Texture2D? Find(string name)
        {
            return _textures.GetValueOrDefault(name);
        }

        /// <summary>Loads a background that is deliberately kept out of the atlas.</summary>
        /// <param name="name">Relative path provided by the skin manifest.</param>
        /// <returns>The texture with its mipmaps, or null when the file is missing or cannot be decoded.</returns>
        internal Texture2D? Independent(string name)
        {
            var file = _source.FindFileAt(name);
            if (file == null)
            {
                return null;
            }
            using var encoded = EncodedImage.Open(file);
            using var pixels = encoded.Decode();
            if (pixels == null)
            {
                MajDebug.LogWarning(nameof(SkinAtlas), $"Skin image '{name}' could not be decoded; it is left unassigned.");
                return null;
            }
            using var image = pixels.ToImage();
            image.GenerateMipmaps();
            return ImageTexture.CreateFromImage(image);
        }

        /// <summary>Inspects an image header and retains its assignment without decoding the entire skin.</summary>
        /// <param name="name">The source skin asset path.</param>
        /// <param name="assign">The original CustomSkin sprite assignment.</param>
        /// <param name="border">Unity sprite borders used by sliced hold textures.</param>
        internal void Add(string name, Action<Texture2D?> assign, Vector4 border = default)
        {
            var file = _source.FindFileAt(name);
            if (file == null)
            {
                assign(null);
                return;
            }
            var encoded = EncodedImage.Open(file);
            if (!encoded.IsSupported)
            {
                MajDebug.LogWarning(nameof(SkinAtlas), $"Skin image '{name}' is not a supported image; it is left unassigned.");
                encoded.Dispose();
                assign(null);
                return;
            }
            _sizes.Add((encoded.Width, encoded.Height));
            _sources.Add((name, encoded, assign, border));
        }

        /// <summary>Builds the source atlas one image at a time and binds its regions on the Godot thread.</summary>
        /// <returns>The texture that owns the sprites or null for an empty skin.</returns>
        internal Texture2D? BuildAndAssign()
        {
            if (_sizes.Count == 0)
            {
                return null;
            }
            var limit = Math.Min(8192, MajRenderScale.MaxTextureSize);
            var layout = AtlasLayout.Create(_sizes, 2, limit);
            if (layout.Scale < 1.0)
            {
                MajDebug.LogWarning(nameof(SkinAtlas), $"Skin images exceed a {limit}-pixel atlas; scaling them by {layout.Scale:F3}.");
            }
            Scale = (float)layout.Scale;
            using var image = Image.CreateEmpty(layout.Width, layout.Height, false, Image.Format.Rgba8);
            var loaded = new bool[layout.Count];
            for (var i = 0; i < layout.Count; i++)
            {
                var slot = layout[i];
                var source = _sources[i];
                using var encoded = source.Image;
                using var pixels = encoded.Decode();
                if (pixels == null)
                {
                    MajDebug.LogWarning(nameof(SkinAtlas), $"Skin image '{source.Name}' could not be decoded; it is left unassigned.");
                    source.Assign(null);
                    continue;
                }
                using var sprite = pixels.ToImage();
                if (sprite.GetWidth() != slot.Width || sprite.GetHeight() != slot.Height)
                {
                    sprite.Resize(slot.Width, slot.Height, Image.Interpolation.Bilinear);
                }
                image.BlitRect(sprite, new Rect2I(0, 0, slot.Width, slot.Height), new Vector2I(slot.X, slot.Y));
                loaded[i] = true;
            }
            image.GenerateMipmaps();
            var texture = ImageTexture.CreateFromImage(image);
            for (var i = 0; i < layout.Count; i++)
            {
                if (!loaded[i])
                {
                    continue;
                }
                var source = _sources[i];
                var slot = layout[i];
                var region = new AtlasTexture
                {
                    ResourceName = source.Name,
                    Atlas = texture,
                    Region = new Rect2(slot.X, slot.Y, slot.Width, slot.Height),
                    FilterClip = true
                };
                if (source.Border != Vector4.Zero)
                {
                    region.SetMeta("sprite_border", source.Border * (float)layout.Scale);
                }
                _textures[source.Name] = region;
                source.Assign(region);
            }
            _sizes.Clear();
            _sources.Clear();
            return texture;
        }
    }
}
