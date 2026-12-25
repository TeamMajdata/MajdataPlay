#nullable enable
using Godot;
using MajdataPlay.Net;
using MajdataPlay.Scenes.List;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Populates the converted Unity cover slots and dispatches the original menu gestures.</summary>
    public sealed partial class ListScene : Node
    {
        /// <summary>Original menu, swipe, online timers and navigation controller.</summary>
        private ListManager? _manager;

        /// <summary>The converted cover carousel.</summary>
        private const string Covers = "CanvasTemplate/Main_Display/CoverList";

        /// <summary>Gets the original B2 favorite interaction.</summary>
        internal FavoriteAdder Favorite { get; } = new();

        /// <summary>Gets the original player profile panel on the sub-display.</summary>
        internal UserInfoDisplayer Profile { get; private set; } = null!;

        /// <summary>Gets the settled-song controller shared with the original cover list.</summary>
        internal CenterCoverDisplayer CenterCover { get; private set; } = null!;

        /// <summary>Colors exported from the Unity runtime database in chart order.</summary>
        internal Color[] DifficultyColors { get; private set; } = Array.Empty<Color>();

        /// <summary>The original foreground and thumbnail binding controller.</summary>
        internal CoverListManager Carousel { get; private set; } = null!;

        /// <summary>Initializes local collection mode and removes unbound preview content.</summary>
        public override void _Ready()
        {
            var session = PlayerSession.Instance;
            session.Enter(this);
            _ = session.RevealAsync(this, 2);
            DifficultyColors = GetMeta("difficulty_colors").AsColorArray();
            var canvas = GetNode<Control>("CanvasTemplate");
            Profile = new UserInfoDisplayer(canvas.GetNode<Control>("Sub_Display/UserInfo"));
            foreach (var path in new[]
            {
                "CanvasTemplate/Sub_Display/MajRadar",
                "CanvasTemplate/Sub_Display/ChartVisualDisplayer",
                Covers + "/CenterCoverDisplayer/ChartMetadataDisplayer/InfoB",
                Covers + "/WhenCollectionIsEmpty"
            })
            {
                GetNode<Control>(path).Hide();
            }
            var keyword = session.Order.Keyword;
            SetIndicator("List filtered", !string.IsNullOrEmpty(keyword), keyword);
            SetIndicator("Mod", MajEnv.SystemSettings.Mod.IsAnyModActive());
            var hint = GetNode<Label>("CanvasTemplate/Sub_Display/HINT");
            hint.Text = session.Text("MAJTEXT_LIST_INPUT_HINT");
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            CenterCover = new CenterCoverDisplayer(this, Favorite);
            Carousel = new CoverListManager(this, GetNode<Control>(Covers), session.Catalog);
            _manager = new ListManager(this);
        }

        /// <summary>Restores the converted song and folder slots after the controller resolves its selection.</summary>
        /// <param name="catalog">The source sorted collection manager.</param>
        internal void BindCollections(CollectionListManager catalog)
        {
            catalog.Bind(GetNode<Control>("CanvasTemplate/Main_Display/CollectionList"), this);
            Refresh();
        }

        /// <summary>Applies the source filter and modifier indicators without parsing user input as markup.</summary>
        /// <param name="name">The indicator rectangle from the converted list.</param>
        /// <param name="visible">Whether its source condition is active.</param>
        /// <param name="keyword">The confirmed search keyword for the filter indicator.</param>
        private void SetIndicator(string name, bool visible, string? keyword = null)
        {
            var panel = GetNode<Control>(Covers + "/Inicators/" + name);
            panel.Visible = visible;
            if (!visible)
            {
                return;
            }
            var label = panel.GetNode<RichTextLabel>("Text (TMP)");
            label.Clear();
            label.PushColor(label.GetMeta("prefix_color").AsColor());
            label.AddText(label.GetMeta("prefix").AsString());
            label.Pop();
            label.PushColor(label.GetMeta("content_color").AsColor());
            label.AddText(keyword == null ? label.GetMeta("content").AsString() : " " + keyword);
            label.Pop();
        }

        /// <summary>Advances the shared controller and refreshes the converted displays after input.</summary>
        /// <param name="delta">Time in seconds since the previous frame.</param>
        public override void _Process(double delta)
        {
            _manager?.Update();
            Profile.Update();
            CenterCover.LateUpdate();
            PlayerSession.Instance.Catalog.UpdateTitles((float)delta);
            var wasFavorite = Favorite.IsFavorite;
            Favorite.LateUpdate();
            if (Favorite.IsFavorite != wasFavorite)
            {
                CenterCover.RefreshFavorite();
                Refresh();
            }
        }

        /// <summary>Synchronizes the original cover window after a collection or level change.</summary>
        internal void Refresh()
        {
            var session = PlayerSession.Instance;
            CenterCover.SetDifficulty((int)session.Level);
            Carousel.SetDifficulty((int)session.Level);
            Carousel.Restore(session.Songs);
        }

        /// <summary>Shares a request between the foreground cover and thumbnail for the same online chart.</summary>
        /// <param name="online">Selected source song.</param>
        /// <param name="cover">One existing image in the exported pool.</param>
        /// <param name="loading">Its loading indicator.</param>
        /// <param name="delay">Delay supplied by the original cursor.</param>
        /// <param name="token">Cancelled when the slot is returned to the pool.</param>
        internal void RequestCover(OnlineSongDetail online, TextureRect cover, Control loading, int delay, CancellationToken token)
        {
            loading.Show();
            var request = PlayerSession.Instance.LoadCoverAsync(online, delay, token);
            var task = ShowCoverAsync(request, cover, loading, token);
            PlayerSession.Instance.TrackSelectionTask(task, token);
        }

        /// <summary>Applies a completed request only to its original converted slot.</summary>
        /// <param name="request">Shared transfer of this chart's image.</param>
        /// <param name="target">The exported cover or thumbnail control.</param>
        /// <param name="loading">The slot's original loading indicator.</param>
        /// <param name="token">Cancelled on rebinding and on scene exit.</param>
        /// <returns>A task tracked by the same session as the metadata request.</returns>
        /// <exception cref="OperationCanceledException">The slot is no longer bound.</exception>
        private static async Task ShowCoverAsync(Task<Texture2D?> request, TextureRect target, Control loading, CancellationToken token)
        {
            try
            {
                var texture = await request;
                token.ThrowIfCancellationRequested();
                target.Texture = texture;
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    loading.Hide();
                }
            }
        }

        /// <summary>Pauses the original recommendation dwell timer when the application loses focus.</summary>
        /// <param name="what">The application lifecycle notification from the Godot window.</param>
        public override void _Notification(int what)
        {
            if (what == NotificationApplicationFocusOut)
            {
                RecommendImpressions.Suspend();
            }
            else if (what == NotificationApplicationFocusIn)
            {
                RecommendImpressions.Resume();
            }
        }

        /// <summary>Releases preview audio and cancels analysis on every navigation route.</summary>
        public override void _ExitTree()
        {
            _manager?.Dispose();
            PlayerSession.Instance.Catalog?.Unbind();
            Carousel?.Dispose();
            CenterCover?.Dispose();
        }
    }
}
