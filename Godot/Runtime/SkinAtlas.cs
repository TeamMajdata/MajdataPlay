#nullable enable
using Godot;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.Storage;
using MajdataPlay.Scenes.Game.Notes.Skins;
using SkiaSharp;
using System;
using System.Collections.Generic;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Maps the Unity skin's sprite assignments and packing layout to one Godot texture.</summary>
    internal sealed class SkinAtlas
    {
        /// <summary>The selected storage directory.</summary>
        private readonly StorageDirectory _source;

        /// <summary>Shipped graphics used by the player when a custom skin omits a sprite.</summary>
        private readonly StorageDirectory _default;

        /// <summary>Source names and sprite assignments supplied by CustomSkin.</summary>
        private readonly List<(string Name, StorageFile File, Action<Texture2D?> Assign, Vector4 Border)> _sources = new();

        /// <summary>Image header sizes in the original registration order.</summary>
        private readonly List<(int Width, int Height)> _sizes = new();

        /// <summary>Regions shared by the gameplay and judgment renderers.</summary>
        private readonly Dictionary<string, Texture2D> _textures = new(StringComparer.Ordinal);

        /// <summary>Opens the skin and the underlying default artwork directory.</summary>
        /// <param name="source">The skin chosen by the shared manager.</param>
        internal SkinAtlas(StorageDirectory source)
        {
            _source = source;
            _default = FileSystem.Directory.Open(MajEnv.PackagedAssetsDirectory.Location + "/Skins/default");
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
        /// <returns>The original texture or null for an absent optional background.</returns>
        internal Texture2D? Independent(string name)
        {
            var file = _source.FindFileAt(name) ?? _default.FindFileAt(name);
            return file == null ? null : PlayerSession.Texture(file.Location);
        }

        /// <summary>Inspects an image header and retains its assignment without decoding the entire skin.</summary>
        /// <param name="name">The source skin asset path.</param>
        /// <param name="assign">The original CustomSkin sprite assignment.</param>
        /// <param name="border">Unity sprite borders used by sliced hold textures.</param>
        internal void Add(string name, Action<Texture2D?> assign, Vector4 border = default)
        {
            var file = _source.FindFileAt(name) ?? _default.FindFileAt(name);
            if (file == null)
            {
                assign(null);
                return;
            }
            using var stream = file.OpenRead();
            using var codec = SKCodec.Create(stream);
            if (codec == null)
            {
                MajDebug.LogWarning(nameof(SkinAtlas), $"Unsupported skin image {name}.");
                assign(null);
                return;
            }
            _sizes.Add((codec.Info.Width, codec.Info.Height));
            _sources.Add((name, file, assign, border));
        }

        /// <summary>Builds the source atlas one image at a time and binds its regions on the Godot thread.</summary>
        /// <returns>The texture that owns the sprites or null for an empty skin.</returns>
        internal Texture2D? BuildAndAssign()
        {
            if (_sizes.Count == 0)
            {
                return null;
            }
            var layout = AtlasLayout.Create(_sizes, 2, 8192);
            using var image = Image.CreateEmpty(layout.Width, layout.Height, false, Image.Format.Rgba8);
            var loaded = new bool[layout.Count];
            for (var i = 0; i < layout.Count; i++)
            {
                var slot = layout[i];
                var source = _sources[i];
                using var sprite = new Image();
                if (sprite.LoadPngFromBuffer(source.File.ReadAllBytes()) != Error.Ok)
                {
                    MajDebug.LogWarning(nameof(SkinAtlas), $"Cannot decode {source.Name}.");
                    source.Assign(null);
                    continue;
                }
                sprite.Convert(Image.Format.Rgba8);
                if (sprite.GetWidth() != slot.Width || sprite.GetHeight() != slot.Height)
                {
                    sprite.Resize(slot.Width, slot.Height, Image.Interpolation.Bilinear);
                }
                image.BlitRect(sprite, new Rect2I(0, 0, slot.Width, slot.Height), new Vector2I(slot.X, slot.Y));
                loaded[i] = true;
            }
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
