using Cysharp.Threading.Tasks;
using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Net.Models;
using MajdataPlay.Settings.Sync;
using QRCoder;
using System;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using static QRCoder.QRCodeGenerator;
#nullable enable
namespace MajdataPlay.Scenes.Login
{
    internal class LoginManager : MonoBehaviour
    {
        [SerializeField]
        private TextMeshProUGUI _sceneTitle;
        [SerializeField]
        private GameObject _usernameComponent;
        [SerializeField]
        private GameObject _passwordComponent;
        [SerializeField]
        private GameObject _qrCodeComponent;
        [SerializeField]
        private GameObject _qrCodeLoading;
        [SerializeField]
        private GameObject _qrCodeErrorIcon;

        [SerializeField]
        private TMP_InputField _usernameInput;
        [SerializeField]
        private TMP_InputField _passwordInput;
        [SerializeField]
        private GameObject _usernameClearButton;
        [SerializeField]
        private GameObject _passwordClearButton;
        [SerializeField]
        private GameObject _button4;

        [SerializeField]
        private GameObject _loading;
        [SerializeField]
        private GameObject _hintTextObject;
        [SerializeField]
        private TextMeshProUGUI _hintText;

        [FormerlySerializedAs("ErrorColor")]
        [SerializeField]
        private Color _errorColor;

        [FormerlySerializedAs("SucceedColor")]
        [SerializeField]
        private Color _succeedColor;

        private RawImage _qrCodeRawImage = null!;
        /// <summary>Texture allocated for the active QR code, excluding any shared UI textures.</summary>
        private Texture2D? _qrTexture;
        /// <summary>Cancels the current registration and polls when a new code replaces them.</summary>
        private CancellationTokenSource? _qrCancellation;
        /// <summary>Registration belonging to the current QR code.</summary>
        private Task<(string, AuthRequestResponse)>? _authSessionTask;
        /// <summary>Outstanding poll belonging to the current QR code.</summary>
        private Task<EndpointResponse>? _authCheckTask;
        /// <summary>Unscaled seconds remaining until another poll is due.</summary>
        private double _authCheckCooldownSec;
        /// <summary>Interval in seconds between authorization checks.</summary>
        private const double AUTH_CHECK_INTERVAL_SEC = 2d;

        private ApiEndpoint[] _apiEndpoints = Array.Empty<ApiEndpoint>();
        private ApiEndpoint[] _enabledEndpoints = Array.Empty<ApiEndpoint>();

        private bool _isReady = false;
        private bool _isExited = false;
        private static readonly QRCodeGenerator s_qrGenerator = new();
        private static readonly Exception s_exception = new();

        private void Awake()
        {
            _apiEndpoints = MajEnv.ApiEndpoints;
            _qrCodeRawImage = _qrCodeComponent.GetComponent<RawImage>();
            using var rentedApiEndpoints = new PooledList<ApiEndpoint>();
            for (var i = 0; i < _apiEndpoints.Length; i++)
            {
                var endpoint = _apiEndpoints[i];

                rentedApiEndpoints.Add(endpoint);
            }
            _enabledEndpoints = rentedApiEndpoints.ToArray();
            if (_enabledEndpoints.Length == 0)
            {
                MajInstances.SceneSwitcher.SwitchScene("List", false);
                return;
            }
            _loading.SetActive(false);
            Hint();
            _usernameInput.richText = false;
            _passwordInput.richText = false;
            _usernameInput.onValueChanged.AddListener(_ => UpdateClearButtons());
            _passwordInput.onValueChanged.AddListener(_ => UpdateClearButtons());
            UpdateClearButtons();
            LoginProcessor().Forget();
        }
        private void Update()
        {
            if (!_isReady || _isExited)
            {
                return;
            }
            var isUsernameInputClicked = InputManager.IsSensorPressedInThisFrame(SensorArea.B2) ||
                                         InputManager.IsSensorPressedInThisFrame(SensorArea.C) ||
                                         InputManager.IsSensorPressedInThisFrame(SensorArea.E3);
            var isPasswordInputClicked = InputManager.IsSensorPressedInThisFrame(SensorArea.B3) ||
                                         InputManager.IsSensorPressedInThisFrame(SensorArea.B4) ||
                                         InputManager.IsSensorPressedInThisFrame(SensorArea.E4);
            var isUsernameClearBtnClicked = InputManager.IsSensorPressedInThisFrame(SensorArea.D3);
            var isPasswordClearBtnClicked = InputManager.IsSensorPressedInThisFrame(SensorArea.A3);
            if (isUsernameInputClicked)
            {
                Focus(_usernameInput);
            }
            if (isUsernameClearBtnClicked)
            {
                Focus(_usernameInput);
                _usernameInput.text = string.Empty;
            }
            if (isPasswordInputClicked)
            {
                Focus(_passwordInput);
            }
            if (isPasswordClearBtnClicked)
            {
                Focus(_passwordInput);
                _passwordInput.text = string.Empty;
            }
        }

        private void UpdateClearButtons()
        {
            _usernameClearButton.SetActive(!string.IsNullOrEmpty(_usernameInput.text));
            _passwordClearButton.SetActive(!string.IsNullOrEmpty(_passwordInput.text));
        }

        /// <summary>Focuses an editable input field without resetting an existing text selection.</summary>
        /// <param name="inputField">The input field to focus when it is editable and not already focused.</param>
        private static void Focus(TMP_InputField inputField)
        {
            if (!inputField.interactable || inputField.readOnly || inputField.isFocused)
            {
                return;
            }
            inputField.Select();
            inputField.ActivateInputField();
            inputField.MoveTextEnd(false);
        }

        /// <summary>Starts a new polling interval without carrying a previous response across codes.</summary>
        /// <param name="sceneToken">Cancellation token tied to scene destruction.</param>
        /// <returns>The cancellation token for this code.</returns>
        private CancellationToken BeginQrSession(CancellationToken sceneToken)
        {
            EndQrSession();
            _authCheckCooldownSec = AUTH_CHECK_INTERVAL_SEC;
            _qrCancellation = CancellationTokenSource.CreateLinkedTokenSource(sceneToken);
            return _qrCancellation.Token;
        }

        /// <summary>Consumes a completed poll once, including failed and cancelled polls.</summary>
        /// <returns>The finished poll or null when no response is ready.</returns>
        private Task<EndpointResponse>? TakeCompletedAuthCheck()
        {
            if (_authCheckTask is not { IsCompleted: true } completed)
            {
                return null;
            }
            _authCheckTask = null;
            return completed;
        }

        /// <summary>Observes faults from requests that can finish after cancellation.</summary>
        /// <param name="request">The discarded request, if any.</param>
        private static void ObserveDiscardedRequest(Task? request)
        {
            if (request is null)
            {
                return;
            }
            if (request.IsCompleted)
            {
                _ = request.Exception;
                return;
            }
            _ = request.ContinueWith(static failed =>
            {
                _ = failed.Exception;
            }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        /// <summary>Stops polling and releases the generated QR texture on the main thread.</summary>
        private void EndQrSession()
        {
            _qrCancellation?.Cancel();
            _qrCancellation?.Dispose();
            _qrCancellation = null;
            ObserveDiscardedRequest(_authSessionTask);
            ObserveDiscardedRequest(_authCheckTask);
            _authSessionTask = null;
            _authCheckTask = null;
            if (_qrTexture != null)
            {
                if (_qrCodeRawImage != null && _qrCodeRawImage.texture == _qrTexture)
                {
                    _qrCodeRawImage.texture = null!;
                }
                Destroy(_qrTexture);
                _qrTexture = null;
            }
        }

        private void OnDestroy()
        {
            EndQrSession();
        }

        private async UniTaskVoid LoginProcessor()
        {
            const int AUTH_FLAG_REQUESTING = 0;
            const int AUTH_FLAG_WAIT_FOR_PERMIT = 1;
            const int AUTH_FLAG_ERROR = 2;

            var sceneToken = destroyCancellationToken;
            var sceneSwitcher = MajInstances.SceneSwitcher;
            for (var i = 0; i < _enabledEndpoints.Length; i++)
            {
                var endpoint = _enabledEndpoints[i];
                _loading.SetActive(false);
                Hint();
                var siteName = endpoint.Name;
                if (string.IsNullOrEmpty(siteName))
                {
                    siteName = endpoint.Url.Host;
                }
                _sceneTitle.text = $"Login to {siteName}";

                _qrCodeComponent.SetActive(true);
                _qrCodeErrorIcon.SetActive(false);
                _qrCodeLoading.SetActive(true);
                _usernameComponent.SetActive(true);
                _passwordComponent.SetActive(true);

                _qrCodeRawImage.texture = null!;
                _qrCodeRawImage.color = new Color(0.5f, 0.5f, 0.5f);
                _usernameInput.text = endpoint.RuntimeConfig.AuthUsername ?? string.Empty;
                _passwordInput.text = endpoint.RuntimeConfig.AuthPassword ?? string.Empty;
                await sceneSwitcher.FadeOutAsync();
                sceneToken.ThrowIfCancellationRequested();
                var authProcessFlag = AUTH_FLAG_REQUESTING;
                var authRequestId = string.Empty;
                var qrToken = BeginQrSession(sceneToken);
                _authSessionTask = RegistryAuthSession(endpoint, qrToken).AsTask();
                while (true)
                {
                    _isReady = true;
                    _usernameInput.readOnly = false;
                    _passwordInput.readOnly = false;
                    var isRefreshQRCodeRequested = InputManager.IsSensorPressedInThisFrame(SensorArea.A6) ||
                                                   InputManager.IsSensorPressedInThisFrame(SensorArea.B6) ||
                                                   InputManager.IsSensorPressedInThisFrame(SensorArea.E7);
                    try
                    {
                        if (authProcessFlag == AUTH_FLAG_REQUESTING)
                        {
                            var registration = _authSessionTask!;
                            if (registration.IsCompletedSuccessfully)
                            {
                                var (location, authRsp) = registration.Result;
                                using var qrCodeData = s_qrGenerator.CreateQrCode(location, ECCLevel.Q);
                                using var qrCode = new PngByteQRCode(qrCodeData);
                                var pngBytes = qrCode.GetGraphic(20, false);
                                _qrTexture = new Texture2D(0, 0);
                                authRequestId = authRsp.RequestId;
                                _qrTexture.LoadImage(pngBytes);
                                _qrCodeRawImage.texture = _qrTexture;
                                _qrCodeLoading.SetActive(false);
                                _qrCodeErrorIcon.SetActive(false);
                                _qrCodeRawImage.color = Color.white;

                                authProcessFlag = AUTH_FLAG_WAIT_FOR_PERMIT;
                            }
                            else if (registration.IsFaulted || registration.IsCanceled)
                            {
                                authProcessFlag = AUTH_FLAG_ERROR;
                                _qrCodeErrorIcon.SetActive(true);
                                _qrCodeLoading.SetActive(false);
                                if (registration.Exception is { } error)
                                {
                                    MajDebug.LogException(error);
                                }
                            }
                        }
                        else if (authProcessFlag == AUTH_FLAG_WAIT_FOR_PERMIT && !isRefreshQRCodeRequested)
                        {
                            if (TakeCompletedAuthCheck() is { } task)
                            {
                                if (task.Exception is { } error)
                                {
                                    MajDebug.LogError("Auth check failed");
                                    MajDebug.LogException(error);
                                }
                                else if (task.IsCompletedSuccessfully)
                                {
                                    var rsp = task.Result;
                                    if (rsp.StatusCode is HttpStatusCode.OK)
                                    {
                                        EndQrSession();
                                        MajDebug.LogDebug("User has granted authorization");
                                        _loading.SetActive(true);
                                        _isReady = false;
                                        MajDebug.LogDebug("Checking login status");
                                        var getUserInfoTask = FetchUserDataAsync(endpoint, sceneToken);
                                        while (!getUserInfoTask.IsCompleted)
                                        {
                                            await UniTask.Yield(sceneToken);
                                        }
                                        MajDebug.LogInfo("Logged in");
                                        endpoint.RuntimeConfig.AuthMethod = NetAuthMethodOption.QRCode;
                                        var userInfo = (UserProfile?)null;
                                        var userScores = Array.Empty<MajNetAccountSongScore>();
                                        if (getUserInfoTask.IsCompletedSuccessfully)
                                        {
                                            var userData = getUserInfoTask.Result;
                                            userInfo = userData.Profile;
                                            userScores = userData.Scores;
                                        }
                                        ScoreManager.LoadOnlineScores(endpoint, userScores);
                                        await UpdateApiEndpointRuntimeConfigAsync(endpoint, userInfo);
                                        await AttachUserSettingsAsync(endpoint);
                                        break;
                                    }
                                    else if (rsp.StatusCode is HttpStatusCode.Accepted)
                                    {
                                        // Still waiting for user to authorize
                                        MajDebug.LogDebug("No user has granted authorization");
                                    }
                                    else if (rsp.StatusCode is HttpStatusCode.NotFound)
                                    {
                                        MajDebug.LogDebug("The authorization session has expired.");
                                        isRefreshQRCodeRequested = true;
                                    }
                                    else
                                    {
                                        MajDebug.LogError($"Auth check returned unexpected status code: {rsp.StatusCode}");
                                    }
                                }
                            }
                            else if (_authCheckTask is null)
                            {
                                if (_authCheckCooldownSec <= 0)
                                {
                                    _authCheckTask = Online.Machine.AuthCheckAsync(endpoint, authRequestId, qrToken).AsTask();
                                    _authCheckCooldownSec = AUTH_CHECK_INTERVAL_SEC;
                                    MajDebug.LogDebug("Checking the auth session");
                                }
                                else
                                {
                                    _authCheckCooldownSec -= MajTimeline.UnscaledDeltaTime;
                                }
                            }
                        }

                        if (isRefreshQRCodeRequested && authProcessFlag is (AUTH_FLAG_WAIT_FOR_PERMIT or AUTH_FLAG_ERROR))
                        {
                            qrToken = BeginQrSession(sceneToken);
                            authProcessFlag = AUTH_FLAG_REQUESTING;
                            _qrCodeErrorIcon.SetActive(false);
                            _qrCodeLoading.SetActive(true);
                            _qrCodeRawImage.color = new Color(0.5f, 0.5f, 0.5f);
                            if (!string.IsNullOrEmpty(authRequestId))
                            {
                                await RevokeAuthSession(endpoint, authRequestId, sceneToken);
                            }
                            authRequestId = string.Empty;
                            _authSessionTask = RegistryAuthSession(endpoint, qrToken).AsTask();
                        }
                        //cancel button
                        if (InputManager.IsSensorClickCompletedInThisFrame(SensorArea.A5) ||
                            InputManager.IsButtonClickCompletedInThisFrame(ButtonZone.A5))
                        {
                            EndQrSession();
                            if (!string.IsNullOrEmpty(authRequestId))
                            {
                                await sceneSwitcher.FadeInAsync();
                                sceneToken.ThrowIfCancellationRequested();
                                await RevokeAuthSession(endpoint, authRequestId, sceneToken);
                            }
                            _usernameInput.DeactivateInputField();
                            _passwordInput.DeactivateInputField();
                            break;
                        }
                        //login button
                        else if (InputManager.IsSensorClickCompletedInThisFrame(SensorArea.A4) ||
                            InputManager.IsButtonClickCompletedInThisFrame(ButtonZone.A4) ||
                            (endpoint.AutoLogin == true
                            && SceneSwitcher.LastScene == MajScenes.Title
                            && !string.IsNullOrEmpty(endpoint.Username)
                            && !string.IsNullOrEmpty(endpoint.Password)))
                        {
                            _isReady = false;
                            Hint();
                            _usernameInput.readOnly = true;
                            _passwordInput.readOnly = true;

                            _usernameInput.DeactivateInputField();
                            _passwordInput.DeactivateInputField();

                            var username = _usernameInput.text;
                            var password = _passwordInput.text;
                            MajDebug.LogInfo("Trying to log in via Plain");
                            var task = Online.Account.LoginAsync(endpoint, username, password, sceneToken);

                            _loading.SetActive(true);
                            while (!task.IsCompleted)
                            {
                                await UniTask.Yield(sceneToken);
                            }
                            _loading.SetActive(false);
                            if (!task.IsCompletedSuccessfully)
                            {
                                sceneToken.ThrowIfCancellationRequested();
                                if (task.AsTask().Exception is { } error)
                                {
                                    MajDebug.LogException(error);
                                    Hint(error.ToString(), true);
                                }
                                continue;
                            }
                            var rsp = task.Result;
                            if (!rsp.IsSuccessfully)
                            {
                                MajDebug.LogError($"Login failed:\nStatusCode:{rsp.StatusCode}\nErrorCode:{rsp.ErrorCode}\nMessage:{rsp.Message}");
                                var errMsg = rsp.ErrorCode switch
                                {
                                    HttpErrorCode.Timeout => "MAJTEXT_LOGIN_CONNECT_TIMEOUT",
                                    HttpErrorCode.InvalidRequest => rsp.Message,
                                    HttpErrorCode.Unreachable => "MAJTEXT_LOGIN_CONNECT_UNREACHABLE",
                                    HttpErrorCode.Unsuccessful => rsp.StatusCode switch
                                    {
                                        HttpStatusCode.Unauthorized => "MAJTEXT_ONLINE_USERNAME_OR_PASSWORD_INCORRECT",
                                        HttpStatusCode.MethodNotAllowed => "MAJTEXT_ONLINE_METHOD_NOT_ALLOWED",
                                        // LoginAsync tells pending verification and banned accounts apart
                                        HttpStatusCode.Forbidden => string.IsNullOrEmpty(rsp.Message) ? "MAJTEXT_ONLINE_ACCESS_FORBIDDEN" : rsp.Message,
                                        _ => "MAJTEXT_LOGIN_UNKNOWN_ERROR"
                                    },
                                    _ => "MAJTEXT_LOGIN_UNKNOWN_ERROR"
                                };
                                Hint($"{"MAJTEXT_LOGIN_LOGIN_FAILED".i18n()}:\n{errMsg.i18n()}", true);
                                endpoint.AutoLogin = false;
                                continue;
                            }
                            else
                            {
                                MajDebug.LogInfo("Logged in");
                                EndQrSession();
                                Hint("MAJTEXT_LOGIN_LOGIN_SUCCESS".i18n(), false);
                                _loading.SetActive(true);
                                var getUserInfoTask = FetchUserDataAsync(endpoint, sceneToken);
                                if (!string.IsNullOrEmpty(authRequestId))
                                {
                                    await RevokeAuthSession(endpoint, authRequestId, sceneToken);
                                }
                                while (!getUserInfoTask.IsCompleted)
                                {
                                    await UniTask.Yield(sceneToken);
                                }
                                endpoint.RuntimeConfig.AuthMethod = NetAuthMethodOption.Plain;
                                endpoint.RuntimeConfig.AuthUsername = username;
                                endpoint.RuntimeConfig.AuthPassword = password;
                                var userInfo = (UserProfile?)null;
                                var userScores = Array.Empty<MajNetAccountSongScore>();
                                if (getUserInfoTask.IsCompletedSuccessfully)
                                {
                                    var userData = getUserInfoTask.Result;
                                    userInfo = userData.Profile;
                                    userScores = userData.Scores;
                                }
                                ScoreManager.LoadOnlineScores(endpoint, userScores);
                                Hint();
                                _loading.SetActive(false);
                                await UpdateApiEndpointRuntimeConfigAsync(endpoint, userInfo);
                                await AttachUserSettingsAsync(endpoint);
                                break;
                            }
                        }
                    }
                    finally
                    {
                        await UniTask.Yield(sceneToken);
                    }
                }
                await sceneSwitcher.FadeInAsync();
                sceneToken.ThrowIfCancellationRequested();
                _isReady = false;
            }
            EnterList();
        }
        private void EnterList()
        {
            if (_isExited)
            {
                return;
            }
            _isExited = true;
            RefreshListBackgroundAsync();
        }
        /// <summary>Refreshes online collections, recommendations and online favorites before returning to the list scene.</summary>
        private static async void RefreshListBackgroundAsync()
        {
            var sceneSwitcher = MajInstances.SceneSwitcher;
            await sceneSwitcher.FadeInAsync();
            sceneSwitcher.SwitchScene("Empty", false);
            await UniTask.Delay(400);
            var progress = new Progress<string>();
            progress.ProgressChanged += (o, e) =>
            {
                MajInstances.SceneSwitcher.SetLoadingText(e);
            };
            var task = RefreshOnlineScoresAndChartsAsync(progress);
            while (!task.IsCompleted)
            {
                await UniTask.Yield();
            }
            if (!task.IsCompletedSuccessfully)
            {
                sceneSwitcher.SetLoadingText("MAJTEXT_ERR_SCAN_CHARTS_FAILED".i18n(), Color.red);
                await UniTask.Delay(3000);
            }
            else
            {
                sceneSwitcher.SetLoadingText(string.Empty);
            }
            // Before the favorites, which may leave an error on the loading screen
            var recommendTask = SongStorage.RefreshRecommendAsync(progress);
            while (!recommendTask.IsCompleted)
            {
                await UniTask.Yield();
            }
            var task2 = SongStorage.RefreshUserOnlineFavAsync(progress);
            while (!task2.IsCompleted)
            {
                await UniTask.Yield();
            }
            if (!task2.IsCompletedSuccessfully || !task2.Result)
            {
                sceneSwitcher.SetLoadingText("MAJTEXT_ERR_SCAN_ONLINE_FAV_COLLECTION_FAILED".i18n(), Color.red);
            }
            else
            {
                sceneSwitcher.SetLoadingText(string.Empty);
            }

            await UniTask.Delay(500);
            sceneSwitcher.SwitchScene("List", false);
        }
        /// <summary>Refreshes all endpoint lists before resolving old local and signed-in online score identities.</summary>
        /// <param name="progress">Reports chart-list refresh progress.</param>
        /// <returns>A task completing after the lists and their legacy scores have been refreshed.</returns>
        private static async Task RefreshOnlineScoresAndChartsAsync(IProgress<string> progress)
        {
            var token = Application.exitCancellationToken;
            await SongStorage.RefreshOnline(progress, token);
            await ScoreManager.MigrateLegacyScoresAsync(
                SongStorage.Collections.SelectMany(collection => collection.GetOriginSnapshot()).Where(song => song.IsOnline), token);
        }

        /// <summary>Switches the user settings to the copy of the account, and warns when the local copy stays in use.</summary>
        /// <param name="endpoint">The endpoint the user just logged in on.</param>
        /// <returns>A task completing when the settings have a source for this session.</returns>
        private async UniTask AttachUserSettingsAsync(ApiEndpoint endpoint)
        {
            var result = await UserSettingSync.AttachAsync(endpoint);
            if (result is UserSettingAttachResult.Degraded)
            {
                Hint("MAJTEXT_LOGIN_SETTING_SYNC_FAILED".i18n(), true);
                // Keep the message readable before the login scene fades out to the list.
                await UniTask.Delay(1500);
            }
        }

        private async ValueTask<UserData> FetchUserDataAsync(ApiEndpoint endpoint, CancellationToken token = default)
        {
            var fetchProfileRsp = await Online.Account.GetProfileAsync(endpoint, token);
            var userScores = await Online.Account.GetScoresAsync(endpoint, token);
            var userInfo = default(UserProfile?);
            if (fetchProfileRsp.TryDeserialize(out var userInfoOut, out var e))
            {
                userInfo = userInfoOut;
            }
            else
            {
                MajDebug.LogError("Failed to get user profile");
                MajDebug.LogException(e);
            }
            token.ThrowIfCancellationRequested();
            return new()
            {
                Profile = userInfo,
                Scores = userScores,
            };
        }
        private async UniTask UpdateApiEndpointRuntimeConfigAsync(ApiEndpoint endpoint, UserProfile? userInfo)
        {
            var runtimeConfig = endpoint.RuntimeConfig;
            if (userInfo is not null)
            {
                MajDebug.LogInfo("Downloading user avatar...");
                var result = (UserProfile)userInfo;
                _loading.SetActive(true);
                Hint("MAJTEXT_LOGIN_DOWNLOADING_AVATAR".i18n(), false);
                var avatarTask = Online.Account.GetAvatarAsync(endpoint, result.AvatarId, onError: Hint);
                while (!avatarTask.IsCompleted)
                {
                    await UniTask.Yield();
                }
                _loading.SetActive(false);
                if (avatarTask.IsCompletedSuccessfully && avatarTask.Result is not null)
                {
                    Hint();
                    runtimeConfig.Avatar = avatarTask.Result;
                    MajDebug.LogInfo("User avatar has been downloaded");
                }
                runtimeConfig.Username = result.Username;
                runtimeConfig.Nickname = result.DisplayName;
            }
            else
            {
                runtimeConfig.Avatar = null;
                if (runtimeConfig.AuthMethod == NetAuthMethodOption.Plain && !string.IsNullOrEmpty(runtimeConfig.AuthUsername))
                {
                    // May be an email address now; the profile would have given the real username
                    runtimeConfig.Username = runtimeConfig.AuthUsername;
                }
                else
                {
                    runtimeConfig.Username = "???";
                }
                runtimeConfig.Nickname = runtimeConfig.Username;
            }
        }
        private async UniTask RevokeAuthSession(ApiEndpoint endpoint, string authId, CancellationToken token = default)
        {
            var revokeTask = Online.Machine.AuthRevokeAsync(endpoint, authId, token);
            while (!revokeTask.IsCompleted)
            {
                await UniTask.Yield(token);
            }
            token.ThrowIfCancellationRequested();
            if (revokeTask.IsCompletedSuccessfully)
            {
                MajDebug.LogInfo("Successfully revoked the authorization session");
            }
            else if (revokeTask.IsFaulted)
            {
                MajDebug.LogError("Revoking the authorization session failed");
                MajDebug.LogException(revokeTask.AsTask().Exception);
            }
        }
        private async ValueTask<(string, AuthRequestResponse)> RegistryAuthSession(ApiEndpoint endpoint, CancellationToken token = default)
        {
            await UniTask.SwitchToThreadPool();
            EndpointResponse rsp;
            if (!Online.Machine.IsRegistered(endpoint))
            {
                try
                {

                    rsp = await Online.Machine.RegisterAsync(endpoint, MajEnv.SystemSettings.Network.Online.Machine, token);
                    if (!rsp.IsSuccessfully)
                    {
                        throw s_exception;
                    }
                }
                catch
                {
                    MajDebug.LogError("Failed to register QR Code login session");
                    throw;
                }
            }

            try
            {
                rsp = await Online.Machine.AuthRequestAsync(endpoint, token);
                if (!rsp.IsDeserializable || rsp.StatusCode != HttpStatusCode.Created)
                {
                    throw s_exception;
                }
            }
            catch
            {
                MajDebug.LogError("Attempt to request authorization session failed");
                throw;
            }

            var location = string.Empty;
            if (rsp.Headers.TryGetValue("location", out var headers))
            {
                location = headers.FirstOrDefault() ?? string.Empty;
            }
            var e = default(Exception?);
            if (string.IsNullOrEmpty(location) || !rsp.TryDeserialize<AuthRequestResponse?>(out var authRsp, out e) || authRsp is null)
            {
                MajDebug.LogError($"The server returned an invalid response\n{rsp}\nException: {e}");
                throw s_exception;
            }
            return (location, (AuthRequestResponse)authRsp);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Hint(string hintText = "", bool isError = false)
        {
            if (!string.IsNullOrEmpty(hintText))
            {
                _hintText.color = isError ? _errorColor : _succeedColor;
            }
            _hintText.text = hintText;
        }

        private readonly struct AuthRequestResponse
        {
            public string RequestId { get; init; }
        }
        private readonly struct UserData
        {
            public UserProfile? Profile { get; init; }
            public MajNetAccountSongScore[] Scores { get; init; }
        }
    }
}
