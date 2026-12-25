#nullable enable
using Godot;
using MajdataPlay.Scenes.Game.Notes.Skins;
using NUnit.Framework;
using System;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Covers the skin lookup and decoding shared with the Unity atlas builder.</summary>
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
