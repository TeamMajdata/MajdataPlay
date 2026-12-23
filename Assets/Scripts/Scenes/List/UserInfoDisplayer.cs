using MajdataPlay.Net;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
#nullable enable
namespace MajdataPlay
{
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

        /// <summary>The displayed session, cached so frame updates do not look it up again.</summary>
        private ApiEndpointContext? _context;

        void Update()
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
