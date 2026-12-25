#if GODOT
using Mathf = System.MathF;
#else
using MajdataPlay.Editor;
using UnityEngine;
using UnityEngine.UI;
#endif

#nullable enable
namespace MajdataPlay.Scenes.List
{
#if GODOT
    /// <summary>Runs the original favorite hold gesture for the converted cabinet.</summary>
    internal sealed class FavoriteAdder
#else
    public class FavoriteAdder : MonoBehaviour
#endif
    {
#if !GODOT
        /// <summary>Shows the action available for the selected song.</summary>
        private Image _image = null!;
#endif
        /// <summary>Current selection, cleared when the indicator is hidden.</summary>
        private ISongDetail? _song;
#if !GODOT
        /// <summary>Icon for adding the current selection.</summary>
        public Sprite HeartAdd = null!;
        /// <summary>Icon for removing the current selection.</summary>
        public Sprite HeartRemove = null!;

#endif
        /// <summary>Gets whether the current selection is armed for a favorite toggle.</summary>
#if !GODOT
        [field: SerializeField, ReadOnlyField]
#endif
        public bool State { get; private set; }
        /// <summary>Gets or sets the hold threshold for adding a song, in seconds.</summary>
        public float PressToAddTime { get; set; } = 0f;
        /// <summary>Gets or sets the hold threshold for removing a song, in seconds.</summary>
        public float PressToRemoveTime { get; set; } = 0f;

        /// <summary>Accumulated hold time in seconds.</summary>
        private float _pressTimer = 0f;
        /// <summary>Whether the selected song is already a favorite.</summary>
        private bool _isInFav = false;

#if !GODOT
        void Awake()
        {
            _image = GetComponent<Image>();
        }

#endif
        /// <summary>Shows the favorite state for a selection and cancels the previous interaction.</summary>
        /// <param name="song">The song to display.</param>
        public void SetSong(ISongDetail song)
        {
            var isInFav = SongStorage.IsInMyFavorites(song);
            _song = song;
#if !GODOT
            _image.enabled = true;
            _image.sprite = isInFav ? HeartRemove : HeartAdd;
#endif
            _isInFav = isInFav;
            CancelHold();
        }

        /// <summary>Hides the indicator and releases its selection.</summary>
        public void Hide()
        {
            CancelHold();
            _song = null;
#if !GODOT
            _image.enabled = false;
#endif
        }

        /// <summary>Arms the hold or lets its timer decay after a normal release.</summary>
        /// <param name="state">Whether the favorite contact is active.</param>
        public void SetState(bool state)
        {
            State = state;
        }

        /// <summary>Clears both the armed contact and partial progress when another gesture takes over.</summary>
        internal void CancelHold()
        {
            State = false;
            _pressTimer = 0f;
        }

        /// <summary>Toggles the selected song in the favorite collection.</summary>
        public void FavoratePressed()
        {
            if (_song is null)
            {
                return;
            }
            if (_isInFav)
            {
                SongStorage.RemoveFromMyFavorites(_song);
            }
            else
            {
                SongStorage.AddToMyFavorites(_song);
            }
            _isInFav = SongStorage.IsInMyFavorites(_song);
#if !GODOT
            _image.sprite = _isInFav ? HeartRemove : HeartAdd;
#endif
        }
#if GODOT
        /// <summary>Gets the last committed state for the selected chart.</summary>
        internal bool IsFavorite => _isInFav;

        /// <summary>Advances the source timer after the host publishes its input frame.</summary>
        internal void LateUpdate()
#else
        void LateUpdate()
#endif
        {
            if (State)
            {
                _pressTimer += MajTimeline.DeltaTime;
            }
            else
            {
                _pressTimer -= MajTimeline.DeltaTime;
            }
            _pressTimer = Mathf.Max(_pressTimer, 0f);

            if (_pressTimer > (_isInFav ? PressToRemoveTime : PressToAddTime))
            {
                FavoratePressed();
                CancelHold();
            }
        }
    }
}
