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
            if (_context is not { IsLoggedIn: true, AuthMethod: not NetAuthMethodOption.None })
            {
                _usernameDisplayer.text = "Guest";
                _userAvatarDisplayer.sprite = _defaultAvatar;
                _context = null;
            }
            else
            {
                _userAvatarDisplayer.sprite = _context.Avatar ?? _defaultAvatar;
                if (_context.Avatar is null)
                {
                    _errorIcon.SetActive(true);
                }
                _usernameDisplayer.text = _context.Nickname;
            }
        }
    }
}
