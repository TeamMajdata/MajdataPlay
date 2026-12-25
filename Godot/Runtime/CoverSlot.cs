#nullable enable
using Godot;
using System.Threading;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Binds one reusable Unity cover or thumbnail rectangle to Godot's texture and loading controls.</summary>
    internal class CoverSlot
    {
        /// <summary>The original scene initiating cover requests.</summary>
        protected ListScene Owner { get; }

        /// <summary>The exported root used for positioning and draw order.</summary>
        internal Control Root { get; }

        /// <summary>The source cover image.</summary>
        protected TextureRect Image { get; }

        /// <summary>The spinner belonging to this pooled slot.</summary>
        private readonly Control _loading;

        /// <summary>Invalidates delivery when the original pool reuses this slot.</summary>
        private CancellationTokenSource? _pending;

        /// <summary>Binds one source slot without moving or duplicating any of its children.</summary>
        /// <param name="owner">Scene supplying the cover cache.</param>
        /// <param name="root">Converted root of a thumbnail or foreground cover.</param>
        /// <param name="imageName">The image path from its source prefab.</param>
        internal CoverSlot(ListScene owner, Control root, string imageName)
        {
            Owner = owner;
            Root = root;
            Image = root.GetNode<TextureRect>(imageName);
            _loading = root.GetNode<Control>("LoadingPrefab");
            _loading.Hide();
            root.Hide();
        }

        /// <summary>Mirrors a RectTransform anchored position around its exported pivot.</summary>
        /// <param name="value">Original cursor offset in Unity canvas units.</param>
        internal void SetPosition(Vector2 value)
        {
            var origin = Root.GetParent<Control>().Size * new Vector2(Root.AnchorLeft, Root.AnchorTop);
            Root.Position = origin - Root.Size * Root.PivotOffsetRatio + new Vector2(value.X, -value.Y);
        }

        /// <summary>Returns a hidden slot's pending image to the scene cache.</summary>
        /// <param name="state">The original pool's active flag.</param>
        internal virtual void SetActive(bool state)
        {
            if (!state)
            {
                _pending?.Cancel();
                _pending?.Dispose();
                _pending = null;
                Image.Texture = null;
                _loading.Hide();
            }
            Root.SetActive(state);
        }

        /// <summary>Uses the same slot for the current song until the source manager releases it.</summary>
        /// <param name="detail">Song selected by the source binding window.</param>
        /// <param name="loadDelayMS">Delay before uncached art is requested.</param>
        internal virtual void SetSongDetail(ISongDetail detail, int loadDelayMS = 0)
        {
            _pending?.Cancel();
            _pending?.Dispose();
            _pending = null;
            var cached = PlayerSession.CachedCover(detail);
            // The source clears the sprite while a cover is loading, so its mask shows a plain white disc.
            Image.Texture = cached ?? SceneSprites.White;
            _loading.Hide();
            if (cached == null)
            {
                _pending = new CancellationTokenSource();
                Owner.RequestCover(detail, Image, _loading, loadDelayMS, _pending.Token);
            }
        }
    }
}
