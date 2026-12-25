using MajdataPlay.Net;
#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
#endif
#if !GODOT
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
#endif
#nullable enable
namespace MajdataPlay
{
#if GODOT
    internal sealed class UserInfoDisplayer
    {
        /// <summary>The converted account panel.</summary>
        private readonly Control gameObject;

        /// <summary>The player's visible name.</summary>
        private readonly SceneText _usernameDisplayer;

        /// <summary>The profile image supplied by the current endpoint.</summary>
        private readonly SceneImage _userAvatarDisplayer;

        /// <summary>The permitted source image, if present.</summary>
        private readonly Texture2D? _defaultAvatar;

        /// <summary>Indicator shown when the authenticated player has no avatar.</summary>
        private readonly Control _errorIcon;

        /// <summary>Binds the original account display to the Godot controls.</summary>
        /// <param name="panel">The exported UserInfo instance.</param>
        internal UserInfoDisplayer(Control panel)
        {
            gameObject = panel;
            _usernameDisplayer = new SceneText(panel.GetNode<Label>("UserName"));
            var icon = panel.GetNode<TextureRect>("UserIconBg/UserIcon");
            _userAvatarDisplayer = new SceneImage(icon);
            _defaultAvatar = _userAvatarDisplayer.sprite;
            _errorIcon = icon.GetNode<Control>("Error");
        }
#else
    public class UserInfoDisplayer : MonoBehaviour
    {
        [SerializeField]
        [FormerlySerializedAs("username_text")]
        TextMeshProUGUI _usernameDisplayer;

        [SerializeField]
        [FormerlySerializedAs("usericon")]
        Image _userAvatarDisplayer;

        [SerializeField]
        [FormerlySerializedAs("defaultAvatar")]
        Sprite _defaultAvatar;

        [SerializeField]
        [FormerlySerializedAs("Loading_icon")]
        GameObject _loadingIcon;

        [SerializeField]
        [FormerlySerializedAs("Error_icon")]
        GameObject _errorIcon;

#endif
        /// <summary>The displayed session, cached so frame updates do not look it up again.</summary>
        private ApiEndpointContext? _context;

#if GODOT
        /// <summary>Checks for a change to the current account.</summary>
        internal void Update()
#else
        void Update()
#endif
        {
            if (_context is null)
            {
                return;
            }
            Refresh();
        }

        public void DisplayUserInfo(ApiEndpoint? apiEndpoint)
        {
            _context = apiEndpoint is null ? null : MajEnv.Online.FindContext(apiEndpoint);
            gameObject.SetActive(apiEndpoint is not null);

            if (apiEndpoint is not null)
            {
                Refresh();
            }
        }

        public void DisplayFromSong(ISongDetail song)
        {
            DisplayUserInfo(song is OnlineSongDetail onlineSong
                ? onlineSong.ServerInfo
                : null);
        }

        void Refresh()
        {
            if (_context?.UserProfile is not { } profile)
            {
                _usernameDisplayer.text = "Guest";
                _userAvatarDisplayer.sprite = _defaultAvatar;
                _errorIcon.SetActive(false);
                _context = null;
            }
            else
            {
                var avatar = _context.Avatar;
                _userAvatarDisplayer.sprite = avatar ?? _defaultAvatar;
                _errorIcon.SetActive(avatar is null);
                _usernameDisplayer.text = profile.Nickname is { Length: > 0 } nickname ? nickname : profile.Username;
            }
        }
    }
}
