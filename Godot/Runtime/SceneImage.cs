#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Maps Unity image properties to the corresponding texture in a converted canvas.</summary>
    internal sealed class SceneImage
    {
        /// <summary>The rectangle carrying the source sprite.</summary>
        private readonly TextureRect _image;

        /// <summary>Binds an image without changing its transform or size.</summary>
        /// <param name="image">The source image in the converted hierarchy.</param>
        internal SceneImage(TextureRect image)
        {
            _image = image;
        }

        /// <summary>Gets the converted control used for activation and tween ownership.</summary>
        internal Control gameObject => _image;

        /// <summary>Controls whether the source image itself is visible.</summary>
        internal bool enabled
        {
            get => _image.Visible;
            set => _image.Visible = value;
        }

        /// <summary>Gets or sets the original sprite's texture.</summary>
        internal Texture2D? sprite
        {
            get => _image.Texture;
            set
            {
                if (_image.Texture != value)
                {
                    _image.Texture = value;
                }
            }
        }

        /// <summary>Publishes a RawImage texture through the same canvas binding as a sprite.</summary>
        internal Texture2D? texture
        {
            get => sprite;
            set => sprite = value;
        }

        /// <summary>Sets only the texture tint, preserving the colors of child labels.</summary>
        internal Color color
        {
            get => _image.SelfModulate;
            set => _image.SelfModulate = value;
        }
    }
}
