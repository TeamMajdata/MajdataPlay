using AuthorizationCheck = MajdataNet.Client.Models.AuthorizationCheck;
using MajdataNet.Client;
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
    internal class LoginManager : MonoBehaviour, IUiInputRoot
    {
        /// <inheritdoc/>
        MajScenes IUiInputRoot.InputScene => MajScenes.Login;

        /// <summary>Input actions owned by this view.</summary>
        private readonly LoginInputActions _actions = new();

        /// <summary>The pending command slot shared with the authorization loop.</summary>
        private UiCommandMailbox _commandMailbox;

        /// <summary>The generation of the current authorization stage.</summary>
        private uint _authStageGeneration = 1;

        /// <summary>The generation of the current authorization session, advanced on every stage transition.</summary>
        private uint _authSessionGeneration = 1;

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
        private ApiEndpoint[] _apiEndpoints = Array.Empty<ApiEndpoint>();
        private ApiEndpoint[] _enabledEndpoints = Array.Empty<ApiEndpoint>();

        private bool _isReady = false;
        private bool _isExited = false;
        private static readonly QRCodeGenerator s_qrGenerator = new();

        private void Awake()
        {
            Majdata<LoginManager>.Instance = this;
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
        private void OnEnable()
        {
            UiInputRouter.Register(this);
        }

        private void OnDisable()
        {
            UiInputRouter.Unregister(this);
        }

        /// <inheritdoc/>
        void IUiInputHandler.CancelInput()
        {
            InvalidateInputStage();
        }

        /// <summary>Releases input state when the manager is destroyed.</summary>
        private void OnDestroy()
        {
            if (ReferenceEquals(Majdata<LoginManager>.Instance, this))
            {
                Majdata<LoginManager>.Free();
            }
            _isExited = true;
            InvalidateInputStage();
        }

        /// <summary>Checks that this manager is still a live, enabled object.</summary>
        private bool IsAlive => this != null && !_isExited && isActiveAndEnabled;

        /// <summary>Checks that an asynchronous result still belongs to the live authorization stage.</summary>
        /// <param name="stage">The stage generation captured before the await.</param>
        /// <param name="session">The session generation captured before the await.</param>
        /// <returns>Whether the manager is alive and both generations are still current.</returns>
        private bool IsStageCurrent(uint stage, uint session)
        {
            return IsAlive && _authStageGeneration == stage && _authSessionGeneration == session;
        }

        /// <summary>Starts a new authorization stage and drops commands and bindings from the previous stage.</summary>
        /// <returns>The new stage generation.</returns>
        private uint InvalidateInputStage()
        {
            _authStageGeneration++;
            if (_authStageGeneration == 0)
            {
                _authStageGeneration = 1;
            }
            _authSessionGeneration++;
            if (_authSessionGeneration == 0)
            {
                _authSessionGeneration = 1;
            }
            _commandMailbox.Clear();
            _isReady = false;
            _actions.CancelAll();
            return _authStageGeneration;
        }

        /// <summary>Processes the published frame for field focus, clearing and login commands.</summary>
        /// <param name="context">The active input dispatch.</param>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            var frame = context.Frame;
            if (!frame.IsValid)
            {
                return;
            }
            _commandMailbox.Expire(frame);
            if (!_isReady || _isExited)
            {
                return;
            }

            var isUsernameInputClicked = context.TryConsume(_actions.UsernameFocus, UiTrigger.Pressed);
            var isPasswordInputClicked = context.TryConsume(_actions.PasswordFocus, UiTrigger.Pressed);
            var isUsernameClearBtnClicked = context.TryConsume(_actions.UsernameClear, UiTrigger.Pressed);
            var isPasswordClearBtnClicked = context.TryConsume(_actions.PasswordClear, UiTrigger.Pressed);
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

            var commands = UiLoginCommandFlags.None;
            if (context.TryConsume(_actions.RefreshQr, UiTrigger.Pressed))
            {
                commands |= UiLoginCommandFlags.RefreshQrCode;
            }
            if (context.TryConsume(_actions.Cancel, UiTrigger.ClickCompleted))
            {
                commands |= UiLoginCommandFlags.Cancel;
            }
            if (context.TryConsume(_actions.Submit, UiTrigger.ClickCompleted))
            {
                commands |= UiLoginCommandFlags.Submit;
            }
            _commandMailbox.Enqueue(frame, _authStageGeneration, commands);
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

        private async UniTaskVoid LoginProcessor()
        {
            const int AUTH_FLAG_REQUESTING = 0;
            const int AUTH_FLAG_WAIT_FOR_PERMIT = 1;
            const int AUTH_FLAG_ERROR = 2;

            var sceneSwitcher = MajInstances.SceneSwitcher;
            var token = destroyCancellationToken;
            for (var i = 0; i < _enabledEndpoints.Length; i++)
            {
                if (!IsAlive)
                {
                    return;
                }
                var stage = InvalidateInputStage();
                var session = _authSessionGeneration;
                var endpoint = _enabledEndpoints[i];
                var context = Online.GetContext(endpoint);
                var autoLogin = endpoint.AutoLogin && SceneSwitcher.LastScene == MajScenes.Title
                    && !string.IsNullOrEmpty(endpoint.Username) && !string.IsNullOrEmpty(endpoint.Password);
                _loading.SetActive(false);
                Hint();
                var siteName = endpoint.Name;
                if (string.IsNullOrEmpty(siteName))
                {
                    siteName = endpoint.Url.Host;
                }
                _sceneTitle.text = $"Login to {siteName}";

                _qrCodeComponent.SetActive(true);
                _qrCodeLoading.SetActive(true);
                _usernameComponent.SetActive(true);
                _passwordComponent.SetActive(true);

                _qrCodeRawImage.texture = null!;
                _qrCodeRawImage.color = new Color(0.5f, 0.5f, 0.5f);
                _usernameInput.text = context.AuthUsername ?? string.Empty;
                _passwordInput.text = context.AuthPassword ?? string.Empty;
                await sceneSwitcher.FadeOutAsync();
                if (!IsStageCurrent(stage, session))
                {
                    return;
                }
                Task<ApiResult<AuthorizationCheck>>? authCheckTask = null;
                var authProcessFlag = AUTH_FLAG_REQUESTING;
                var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
                var authRequestId = string.Empty;
                var authCheckCooldownSec = 2d;
                var authSessionTask = context.Machine.RequestAuthorizationAsync(MajEnv.SystemSettings.Network.Online.Machine, cts.Token);
                try
                {
                    while (true)
                    {
                        if (!IsAlive)
                        {
                            return;
                        }
                        _isReady = true;
                        _usernameInput.readOnly = false;
                        _passwordInput.readOnly = false;
                        var inputCommands = _commandMailbox.Consume(InputManager.CurrentUiFrame, _authStageGeneration);
                        var isRefreshQRCodeRequested = (inputCommands & UiLoginCommandFlags.RefreshQrCode) != 0;
                        try
                        {
                            if (authProcessFlag == AUTH_FLAG_REQUESTING)
                            {
                                if (authSessionTask.IsCompletedSuccessfully && authSessionTask.Result is { Value: { } request, Location: { } location })
                                {
                                    var qrCodeData = s_qrGenerator.CreateQrCode(location.OriginalString, ECCLevel.Q);
                                    var qrCode = new PngByteQRCode(qrCodeData);
                                    var pngBytes = qrCode.GetGraphic(20, false);
                                    var texture = new Texture2D(0, 0);
                                    authRequestId = request.RequestId;

                                    texture.LoadImage(pngBytes);

                                    _qrCodeRawImage.texture = texture;
                                    _qrCodeLoading.SetActive(false);
                                    _qrCodeErrorIcon.SetActive(false);
                                    _qrCodeRawImage.color = Color.white;

                                    authProcessFlag = AUTH_FLAG_WAIT_FOR_PERMIT;
                                }
                                else if (authSessionTask.IsCompleted)
                                {
                                    authProcessFlag = AUTH_FLAG_ERROR;
                                    _qrCodeErrorIcon.SetActive(true);
                                    _qrCodeLoading.SetActive(false);
                                    if (authSessionTask.IsFaulted)
                                    {
                                        MajDebug.LogException("Network", authSessionTask.Exception!);
                                    }
                                    else if (!authSessionTask.IsCanceled)
                                    {
                                        MajDebug.LogWarning("Network", "[Login] Cabinet registration or QR authorization failed.");
                                    }
                                }
                            }
                            else if (authProcessFlag == AUTH_FLAG_WAIT_FOR_PERMIT)
                            {
                                if (authCheckTask is { } task)
                                {
                                    if (task.IsCompleted && !task.IsCompletedSuccessfully)
                                    {
                                        if (task.IsFaulted)
                                        {
                                            MajDebug.LogException("Network", task.Exception!);
                                        }
                                        authCheckTask = null;
                                    }
                                    else if (task.IsCompletedSuccessfully)
                                    {
                                        var rsp = task.Result;
                                        if (rsp.Value is { IsPending: false })
                                        {
                                            MajDebug.LogDebug("User has granted authorization");
                                            _loading.SetActive(true);
                                            _isReady = false;
                                            MajDebug.LogDebug("Checking login status");
                                            var getUserInfoTask = FetchUserDataAsync(endpoint, token);
                                            while (!getUserInfoTask.IsCompleted)
                                            {
                                                await UniTask.Yield();
                                                if (!IsStageCurrent(stage, session))
                                                {
                                                    return;
                                                }
                                            }
                                            if (!IsStageCurrent(stage, session))
                                            {
                                                return;
                                            }
                                            MajDebug.LogInfo("Logged in");
                                            context.SetAuthentication(NetAuthMethodOption.QRCode);
                                            var userInfo = (UserProfile?)null;
                                            var userScores = Array.Empty<MajNetAccountSongScore>();
                                            if (getUserInfoTask.IsCompletedSuccessfully)
                                            {
                                                var userData = getUserInfoTask.Result;
                                                userInfo = userData.Profile;
                                                userScores = userData.Scores;
                                            }
                                            ScoreManager.LoadOnlineScores(endpoint, userScores);
                                            await UpdateProfileAsync(context, userInfo);
                                            if (!IsStageCurrent(stage, session))
                                            {
                                                return;
                                            }
                                            await AttachUserSettingsAsync(endpoint);
                                            if (!IsStageCurrent(stage, session))
                                            {
                                                return;
                                            }
                                            InvalidateInputStage();
                                            break;
                                        }
                                        else if (rsp.Value is { IsPending: true })
                                        {
                                            // Still waiting for user to authorize
                                            authCheckTask = null;
                                            MajDebug.LogDebug("No user has granted authorization");
                                        }
                                        else if (rsp.StatusCode is HttpStatusCode.NotFound)
                                        {
                                            MajDebug.LogDebug("The authorization session has expired.");
                                            isRefreshQRCodeRequested = true;
                                            authCheckTask = null;
                                        }
                                        else
                                        {
                                            MajDebug.LogError($"Auth check returned unexpected status code: {rsp.StatusCode}");
                                            authCheckTask = null;
                                        }
                                    }
                                }
                                else
                                {
                                    if (authCheckCooldownSec < 0)
                                    {
                                        authCheckTask = context.Client.Machine.CheckAuthorizationAsync(authRequestId, cts.Token);
                                        authCheckCooldownSec = 2d;
                                        MajDebug.LogDebug("Checking the auth session");
                                    }
                                    else
                                    {
                                        var deltaTime = MajTimeline.UnscaledDeltaTime;
                                        if (float.IsFinite(deltaTime) && deltaTime > 0f)
                                        {
                                            authCheckCooldownSec -= deltaTime;
                                        }
                                    }
                                }
                            }

                            //cancel button; a cancelled stage must not continue into refresh or submit
                            if ((inputCommands & UiLoginCommandFlags.Cancel) != 0)
                            {
                                var cancelStage = InvalidateInputStage();
                                var cancelSession = _authSessionGeneration;
                                cts.Cancel();
                                if (!string.IsNullOrEmpty(authRequestId))
                                {
                                    await sceneSwitcher.FadeInAsync();
                                    if (!IsStageCurrent(cancelStage, cancelSession))
                                    {
                                        return;
                                    }
                                    await RevokeAuthSessionAsync(context, authRequestId, token);
                                    if (!IsStageCurrent(cancelStage, cancelSession))
                                    {
                                        return;
                                    }
                                }
                                _usernameInput.DeactivateInputField();
                                _passwordInput.DeactivateInputField();
                                break;
                            }

                            if (isRefreshQRCodeRequested && authProcessFlag is (AUTH_FLAG_WAIT_FOR_PERMIT or AUTH_FLAG_ERROR))
                            {
                                var refreshStage = InvalidateInputStage();
                                var refreshSession = _authSessionGeneration;
                                cts.Cancel();
                                cts.Dispose();
                                cts = CancellationTokenSource.CreateLinkedTokenSource(token);
                                authCheckTask = null;
                                authCheckCooldownSec = 2d;
                                authProcessFlag = AUTH_FLAG_REQUESTING;
                                _qrCodeErrorIcon.SetActive(false);
                                _qrCodeLoading.SetActive(true);
                                _qrCodeRawImage.texture = null!;
                                _qrCodeRawImage.color = new Color(0.5f, 0.5f, 0.5f);
                                if (!string.IsNullOrEmpty(authRequestId))
                                {
                                    await RevokeAuthSessionAsync(context, authRequestId, token);
                                    if (!IsStageCurrent(refreshStage, refreshSession))
                                    {
                                        return;
                                    }
                                    authRequestId = string.Empty;
                                }
                                authSessionTask = context.Machine.RequestAuthorizationAsync(MajEnv.SystemSettings.Network.Online.Machine, cts.Token);
                                stage = refreshStage;
                                session = refreshSession;
                                // The commands belonged to the refreshed stage and must not be replayed.
                                continue;
                            }
                            if (autoLogin || (inputCommands & UiLoginCommandFlags.Submit) != 0)
                            {
                                // Consume this attempt without changing the saved preference for the next launch.
                                autoLogin = false;
                                var submitStage = InvalidateInputStage();
                                var submitSession = _authSessionGeneration;
                                stage = submitStage;
                                session = submitSession;
                                _isReady = false;
                                Hint();
                                _usernameInput.readOnly = true;
                                _passwordInput.readOnly = true;

                                _usernameInput.DeactivateInputField();
                                _passwordInput.DeactivateInputField();

                                var username = _usernameInput.text;
                                var password = _passwordInput.text;
                                MajDebug.LogInfo("Trying to log in via Plain");
                                var task = Online.Account.LoginAsync(endpoint, username, password, token);

                                _loading.SetActive(true);
                                while (!task.IsCompleted)
                                {
                                    await UniTask.Yield();
                                    if (!IsStageCurrent(submitStage, submitSession))
                                    {
                                        return;
                                    }
                                }
                                if (!IsStageCurrent(submitStage, submitSession))
                                {
                                    return;
                                }
                                _loading.SetActive(false);
                                if (!task.IsCompletedSuccessfully)
                                {
                                    var e = task.AsTask().Exception;
                                    MajDebug.LogException(e);
                                    Hint(e.ToString(), true);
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
                                    continue;
                                }
                                else
                                {
                                    MajDebug.LogInfo("Logged in");
                                    Hint("MAJTEXT_LOGIN_LOGIN_SUCCESS".i18n(), false);
                                    _loading.SetActive(true);
                                    var getUserInfoTask = FetchUserDataAsync(endpoint, token);
                                    if (!string.IsNullOrEmpty(authRequestId))
                                    {
                                        await RevokeAuthSessionAsync(context, authRequestId, token);
                                        if (!IsStageCurrent(submitStage, submitSession))
                                        {
                                            return;
                                        }
                                    }
                                    while (!getUserInfoTask.IsCompleted)
                                    {
                                        await UniTask.Yield();
                                        if (!IsStageCurrent(submitStage, submitSession))
                                        {
                                            return;
                                        }
                                    }
                                    if (!IsStageCurrent(submitStage, submitSession))
                                    {
                                        return;
                                    }
                                    context.SetAuthentication(NetAuthMethodOption.Plain, username, password);
                                    var userInfo = (UserProfile?)null;
                                    var userScores = Array.Empty<MajNetAccountSongScore>();
                                    if (getUserInfoTask.IsCompletedSuccessfully)
                                    {
                                        userInfo = getUserInfoTask.Result.Profile;
                                        userScores = getUserInfoTask.Result.Scores;
                                    }
                                    ScoreManager.LoadOnlineScores(endpoint, userScores);
                                    Hint();
                                    _loading.SetActive(false);
                                    await UpdateProfileAsync(context, userInfo);
                                    if (!IsStageCurrent(submitStage, submitSession))
                                    {
                                        return;
                                    }
                                    await AttachUserSettingsAsync(endpoint);
                                    if (!IsStageCurrent(submitStage, submitSession))
                                    {
                                        return;
                                    }
                                    break;
                                }
                            }
                        }
                        finally
                        {
                            await UniTask.Yield();
                        }
                    }
                }
                finally
                {
                    cts.Cancel();
                    cts.Dispose();
                }
                await sceneSwitcher.FadeInAsync();
                if (!IsAlive)
                {
                    return;
                }
                _isReady = false;
                InvalidateInputStage();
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
        /// <summary>Loads the avatar and publishes the profile while this login stage is still active.</summary>
        /// <param name="context">The session that initiated the login.</param>
        /// <param name="profile">The account profile, or null when the server did not provide one.</param>
        /// <returns>A task completing after the profile or its fallback has been applied.</returns>
        private async UniTask UpdateProfileAsync(ApiEndpointContext context, UserProfile? profile)
        {
            if (profile is not UserProfile user)
            {
                context.SetProfile(null, null);
                return;
            }

            var stage = _authStageGeneration;
            var session = _authSessionGeneration;
            MajDebug.LogInfo("Network", "[Login] Downloading user avatar");
            _loading.SetActive(true);
            Hint("MAJTEXT_LOGIN_DOWNLOADING_AVATAR".i18n(), false);
            var avatar = await Online.Account.GetAvatarAsync(context.Endpoint, user.AvatarId, destroyCancellationToken, Hint);
            await UniTask.SwitchToMainThread();
            if (!IsStageCurrent(stage, session))
            {
                return;
            }
            _loading.SetActive(false);
            if (avatar is not null)
            {
                Hint();
                MajDebug.LogInfo("Network", "[Login] User avatar has been downloaded");
            }
            context.SetProfile(user, avatar);
        }

        /// <summary>Withdraws the current QR request without logging its identifier.</summary>
        /// <param name="context">The session that started the request.</param>
        /// <param name="authId">The unescaped request identifier.</param>
        /// <param name="token">Cancels the revoke when this scene is destroyed.</param>
        /// <returns>A task completing after the server answers.</returns>
        /// <exception cref="OperationCanceledException">The scene was destroyed.</exception>
        private static async UniTask RevokeAuthSessionAsync(ApiEndpointContext context, string authId, CancellationToken token)
        {
            var result = await context.Client.Machine.RevokeAuthorizationAsync(authId, token);
            if (!result.IsSuccess)
            {
                MajDebug.LogWarning("Network", $"[Login] QR authorization revoke failed. Status={result.StatusCode}, error={result.Error?.Kind}");
            }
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

        private readonly struct UserData
        {
            public UserProfile? Profile { get; init; }
            public MajNetAccountSongScore[] Scores { get; init; }
        }
    }
}
