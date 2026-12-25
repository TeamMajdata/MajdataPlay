#nullable enable
using Godot;
using MajdataPlay.Scenes.Game.Notes.Skins;
using NUnit.Framework;
using System;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Covers the skin lookup, decoding and mipmaps shared with the Unity atlas builder.</summary>
    [TestFixture]
    public sealed class SkinAtlasTests
    {
        /// <summary>Isolated skin collection.</summary>
        private TemporaryDirectory _directory = null!;

        /// <summary>Creates the skin directory.</summary>
        [SetUp]
        public void SetUp()
        {
            _directory = new TemporaryDirectory();
        }

        /// <summary>Removes the skin directory.</summary>
        [TearDown]
        public void TearDown()
        {
            _directory.Dispose();
        }

        /// <summary>Missing images stay unassigned and the lit holds use the unlit ones of the same skin.</summary>
        [Test]
        public void Load_SearchesOnlyTheSelectedSkin()
        {
            Write("HoldSkins/hold.png", Fill(12, 20, Colors.Red).SavePngToBuffer());

            var skin = new CustomSkin("partial", _directory.Location, true);

            Assert.That(skin.Hold, Is.Not.Null);
            Assert.That(skin.Hold_On, Is.SameAs(skin.Hold));
            Assert.That(skin.Hold_Each, Is.Null);
            Assert.That(skin.Hold_Each_On, Is.Null);
            Assert.That(skin.Tap, Is.Null);
            Assert.That(skin.SubDisplay, Is.Null);
        }

        /// <summary>The content decides the format, whatever the original manifest calls the file.</summary>
        /// <param name="format">Encoder used for the image named tap.png.</param>
        [TestCase("webp")]
        [TestCase("jpg")]
        [TestCase("png")]
        public void Load_DecodesEverySupportedFormat(string format)
        {
            using var source = Fill(16, 16, Colors.Red);
            var bytes = format switch
            {
                "webp" => source.SaveWebpToBuffer(),
                "jpg" => source.SaveJpgToBuffer(1f),
                _ => source.SavePngToBuffer()
            };
            Write("TapSkins/tap.png", bytes);
            Write("SubBackgourd.png", bytes);

            var skin = new CustomSkin("formats", _directory.Location, true);

            foreach (var sprite in new[] { skin.Tap, skin.SubDisplay })
            {
                Assert.That(sprite, Is.Not.Null);
                using var image = sprite!.GetImage();
                Assert.That(image.GetSize(), Is.EqualTo(new Vector2I(16, 16)));
                var color = image.GetPixel(8, 8);
                Assert.That(color.R, Is.GreaterThan(0.95f));
                Assert.That(color.G, Is.LessThan(0.05f));
            }
        }

        /// <summary>The atlas and the independent images carry averaged levels for minified notes.</summary>
        [Test]
        public void Load_GeneratesMipmaps()
        {
            using var source = Image.CreateEmpty(16, 16, false, Image.Format.Rgba8);
            for (var y = 0; y < 16; y++)
            {
                for (var x = 0; x < 16; x++)
                {
                    source.SetPixel(x, y, (x + y) % 2 == 0 ? Colors.White : Colors.Black);
                }
            }
            Write("TapSkins/tap.png", source.SavePngToBuffer());
            Write("SubBackgourd.png", source.SavePngToBuffer());

            var skin = new CustomSkin("mips", _directory.Location, true);

            var region = (AtlasTexture)skin.Tap!;
            AssertAveraged(region.Atlas, (Vector2I)region.Region.Position);
            AssertAveraged(skin.SubDisplay!, Vector2I.Zero);
        }

        /// <summary>Checks the center of the sprite in the second level of a texture.</summary>
        /// <param name="texture">Texture with a black and white checkerboard.</param>
        /// <param name="origin">Position of the checkerboard in the first level.</param>
        private static void AssertAveraged(Texture2D texture, Vector2I origin)
        {
            using var image = texture.GetImage();
            Assert.That(image.HasMipmaps(), Is.True);
            var width = image.GetWidth() / 2;
            var offset = (int)image.GetMipmapOffset(1);
            var center = origin / 2 + new Vector2I(4, 4);
            var value = image.GetData()[offset + (center.Y * width + center.X) * 4];
            Assert.That(value, Is.EqualTo(127).Within(3));
        }

        /// <summary>Creates an opaque image of a single color.</summary>
        /// <param name="width">Width in pixels.</param>
        /// <param name="height">Height in pixels.</param>
        /// <param name="color">Fill color.</param>
        /// <returns>The image owned by the caller.</returns>
        private static Image Fill(int width, int height, Godot.Color color)
        {
            var image = Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
            image.Fill(color);
            return image;
        }

        /// <summary>Stores a skin file, creating its directory.</summary>
        /// <param name="name">Path relative to the skin.</param>
        /// <param name="bytes">Encoded image.</param>
        private void Write(string name, ReadOnlySpan<byte> bytes)
        {
            var directory = _directory.Directory;
            var folder = name.GetBaseDir();
            if (folder.Length != 0)
            {
                directory = directory.CreateDirectory(folder);
            }
            directory.CreateFile(name.GetFile()).WriteAllBytes(bytes.ToArray());
        }
    }
}
