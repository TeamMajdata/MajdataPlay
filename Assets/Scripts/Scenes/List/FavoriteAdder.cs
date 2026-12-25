using MajdataPlay.Editor;
using UnityEngine;
using UnityEngine.UI;

#nullable enable
namespace MajdataPlay.Scenes.List
{
    public class FavoriteAdder : MonoBehaviour
    {
        /// <summary>Shows the action available for the selected song.</summary>
        private Image _image = null!;
        /// <summary>Current selection, cleared when the indicator is hidden.</summary>
        private ISongDetail? _song;
        /// <summary>Icon for adding the current selection.</summary>
        public Sprite HeartAdd = null!;
        /// <summary>Icon for removing the current selection.</summary>
        public Sprite HeartRemove = null!;

        /// <summary>Gets whether the current selection is armed for a favorite toggle.</summary>
        [field: SerializeField, ReadOnlyField]
        public bool State { get; private set; }
        /// <summary>Gets or sets the hold threshold for adding a song, in seconds.</summary>
        public float PressToAddTime { get; set; } = 0f;
        /// <summary>Gets or sets the hold threshold for removing a song, in seconds.</summary>
        public float PressToRemoveTime { get; set; } = 0f;

        /// <summary>Accumulated hold time in seconds.</summary>
        private float _pressTimer = 0f;
        /// <summary>Whether the selected song is already a favorite.</summary>
        private bool _isInFav = false;

        void Awake()
        {
            _image = GetComponent<Image>();
        }

        /// <summary>Shows the favorite state for a selection and cancels the previous interaction.</summary>
        /// <param name="song">The song to display.</param>
        public void SetSong(ISongDetail song)
        {
            var isInFav = SongStorage.IsInMyFavorites(song);
            _song = song;
            _image.enabled = true;
            _image.sprite = isInFav ? HeartRemove : HeartAdd;
            _isInFav = isInFav;
            CancelHold();
        }

        /// <summary>Hides the indicator and releases its selection.</summary>
        public void Hide()
        {
            CancelHold();
            _song = null;
            _image.enabled = false;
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
            _image.sprite = _isInFav ? HeartRemove : HeartAdd;
        }
        void LateUpdate()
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
