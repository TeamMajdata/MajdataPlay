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
        /// <summary>Gets the enabled manager instance that receives the current scene's input frames.</summary>
        internal static LoginManager? Active { get; private set; }

        /// <summary>The username field focus sensors.</summary>
        private readonly UiActionBinding _usernameFocusInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.B2, SensorArea.C, SensorArea.E3);

        /// <summary>The password field focus sensors.</summary>
        private readonly UiActionBinding _passwordFocusInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.B3, SensorArea.B4, SensorArea.E4);

        /// <summary>The username clear sensor.</summary>
        private readonly UiActionBinding _usernameClearInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.D3);

        /// <summary>The password clear sensor.</summary>
        private readonly UiActionBinding _passwordClearInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.A3);

        /// <summary>The QR-code refresh sensors.</summary>
        private readonly UiActionBinding _refreshQrInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.A6, SensorArea.B6, SensorArea.E7);

        /// <summary>The delayed cancel action over the physical and touch A5 controls.</summary>
        private readonly UiActionBinding _cancelInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A5, SensorArea.A5);

        /// <summary>The delayed submit action over the physical and touch A4 controls.</summary>
        private readonly UiActionBinding _submitInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A4, SensorArea.A4);

        /// <summary>The pending command slot shared with the authorization loop.</summary>
        private UiCommandMailbox _commandMailbox;

        /// <summary>The generation of the current authorization stage.</summary>
        private uint _authStageGeneration = 1;

        /// <summary>The generation of the current authorization session, advanced on every stage transition.</summary>
        private uint _authSessionGeneration = 1;

        /// <summary>The frame number of the last dispatched input frame.</summary>
        private ulong _lastInputFrame;

        /// <summary>The input generation of the last dispatched input frame.</summary>
        private uint _lastInputGeneration;

        /// <summary>Whether an input frame has been dispatched to this manager.</summary>
        private bool _hasInputFrame;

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
        /// <summary>Registers this manager as the receiver for the Login scene.</summary>
        private void OnEnable()
        {
            Active = this;
        }

        /// <summary>Unregisters this manager and invalidates its pending login input.</summary>
        private void OnDisable()
        {
            if (ReferenceEquals(Active, this))
            {
                Active = null;
            }
            CancelInput();
            InvalidateInputStage();
        }

        /// <summary>Releases input state when the manager is destroyed.</summary>
        private void OnDestroy()
        {
            if (ReferenceEquals(Active, this))
            {
                Active = null;
            }
            _isExited = true;
            CancelInput();
            InvalidateInputStage();
        }

        /// <summary>Cancels every input binding and forgets the current dispatched frame.</summary>
        private void CancelInput()
        {
            _usernameFocusInput.Cancel();
            _passwordFocusInput.Cancel();
            _usernameClearInput.Cancel();
            _passwordClearInput.Cancel();
            _refreshQrInput.Cancel();
            _cancelInput.Cancel();
            _submitInput.Cancel();
            _hasInputFrame = false;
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
            CancelInput();
            return _authStageGeneration;
        }

        /// <summary>Processes the published frame for field focus, clearing and login commands.</summary>
        /// <param name="frame">The published input frame.</param>
        internal void OnPreUpdate(in UiInputFrame frame)
        {
            if (!frame.IsValid)
            {
                return;
            }
            if (_hasInputFrame && _lastInputFrame == frame.Frame && _lastInputGeneration == frame.Generation)
            {
                return;
            }
            _hasInputFrame = true;
            _lastInputFrame = frame.Frame;
            _lastInputGeneration = frame.Generation;
            _commandMailbox.Expire(frame);
            if (!_isReady || _isExited)
            {
                return;
            }

            var isUsernameInputClicked = _usernameFocusInput.Sample(frame).PressedThisFrame;
            var isPasswordInputClicked = _passwordFocusInput.Sample(frame).PressedThisFrame;
            var isUsernameClearBtnClicked = _usernameClearInput.Sample(frame).PressedThisFrame;
            var isPasswordClearBtnClicked = _passwordClearInput.Sample(frame).PressedThisFrame;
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
            if (_refreshQrInput.Sample(frame).PressedThisFrame)
            {
                commands |= UiLoginCommandFlags.RefreshQrCode;
            }
            if (_cancelInput.Sample(frame).ClickCompletedThisFrame)
            {
                commands |= UiLoginCommandFlags.Cancel;
            }
            if (_submitInput.Sample(frame).ClickCompletedThisFrame)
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
            for (var i = 0; i < _enabledEndpoints.Length; i++)
            {
                if (!IsAlive)
                {
                    return;
                }
                var stage = InvalidateInputStage();
                var session = _authSessionGeneration;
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
                _qrCodeLoading.SetActive(true);
                _usernameComponent.SetActive(true);
                _passwordComponent.SetActive(true);

                _qrCodeRawImage.texture = null!;
                _qrCodeRawImage.color = new Color(0.5f, 0.5f, 0.5f);
                _usernameInput.text = endpoint.RuntimeConfig.AuthUsername ?? string.Empty;
                _passwordInput.text = endpoint.RuntimeConfig.AuthPassword ?? string.Empty;
                await sceneSwitcher.FadeOutAsync();
                if (!IsStageCurrent(stage, session))
                {
                    return;
                }
                var authCheckTask = default(ValueTask<EndpointResponse>?);
                var authProcessFlag = AUTH_FLAG_REQUESTING;
                var cts = new CancellationTokenSource();
                var authRequestId = string.Empty;
                var authCheckCooldownSec = 2d;
                var authSessionTask = RegistryAuthSession(endpoint, cts.Token);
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
                            if (authSessionTask.IsCompletedSuccessfully)
                            {
                                var (location, authRsp) = authSessionTask.Result;
                                var qrCodeData = s_qrGenerator.CreateQrCode(location, ECCLevel.Q);
                                var qrCode = new PngByteQRCode(qrCodeData);
                                var pngBytes = qrCode.GetGraphic(20, false);
                                var texture = new Texture2D(0, 0);
                                authRequestId = authRsp.RequestId;

                                texture.LoadImage(pngBytes);

                                _qrCodeRawImage.texture = texture;
                                _qrCodeLoading.SetActive(false);
                                _qrCodeErrorIcon.SetActive(false);
                                _qrCodeRawImage.color = Color.white;

                                authProcessFlag = AUTH_FLAG_WAIT_FOR_PERMIT;
                            }
                            else if (authSessionTask.IsCompleted)// Faulted or canceled
                            {
                                authProcessFlag = AUTH_FLAG_ERROR;
                                _qrCodeErrorIcon.SetActive(true);
                                _qrCodeLoading.SetActive(false);
                                MajDebug.LogException(authSessionTask.AsTask().Exception);
                            }
                        }
                        else if (authProcessFlag == AUTH_FLAG_WAIT_FOR_PERMIT)
                        {
                            if (authCheckTask is ValueTask<EndpointResponse> task)
                            {
                                if (task.IsCompleted && !task.IsCompletedSuccessfully)
                                {
                                    MajDebug.LogError("Auth check failed");
                                    MajDebug.LogException(task.AsTask().Exception);
                                }
                                else if (task.IsCompletedSuccessfully)
                                {
                                    var rsp = task.Result;
                                    if (rsp.StatusCode is HttpStatusCode.OK)
                                    {
                                        MajDebug.LogDebug("User has granted authorization");
                                        _loading.SetActive(true);
                                        _isReady = false;
                                        MajDebug.LogDebug("Checking login status");
                                        var getUserInfoTask = FetchUserDataAsync(endpoint);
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
                                    else if (rsp.StatusCode is HttpStatusCode.Accepted)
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
                                    authCheckTask = Online.Machine.AuthCheckAsync(endpoint, authRequestId, cts.Token);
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
                                await RevokeAuthSession(endpoint, authRequestId);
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
                            cts = new();
                            authProcessFlag = AUTH_FLAG_REQUESTING;
                            _qrCodeErrorIcon.SetActive(false);
                            _qrCodeLoading.SetActive(true);
                            _qrCodeRawImage.texture = null!;
                            _qrCodeRawImage.color = new Color(0.5f, 0.5f, 0.5f);
                            if (!string.IsNullOrEmpty(authRequestId))
                            {
                                await RevokeAuthSession(endpoint, authRequestId);
                                if (!IsStageCurrent(refreshStage, refreshSession))
                                {
                                    return;
                                }
                                authRequestId = string.Empty;
                            }
                            authSessionTask = RegistryAuthSession(endpoint, cts.Token);
                            stage = refreshStage;
                            session = refreshSession;
                            // The commands belonged to the refreshed stage and must not be replayed.
                            continue;
                        }
                        //login button
                        if ((inputCommands & UiLoginCommandFlags.Submit) != 0 ||
                            (endpoint.AutoLogin == true
                            && SceneSwitcher.LastScene == MajScenes.Title
                            && !string.IsNullOrEmpty(endpoint.Username)
                            && !string.IsNullOrEmpty(endpoint.Password)))
                        {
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
                            var task = Online.Account.LoginAsync(endpoint, username, password);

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
                                endpoint.AutoLogin = false;
                                continue;
                            }
                            else
                            {
                                MajDebug.LogInfo("Logged in");
                                Hint("MAJTEXT_LOGIN_LOGIN_SUCCESS".i18n(), false);
                                _loading.SetActive(true);
                                var getUserInfoTask = FetchUserDataAsync(endpoint);
                                if (!string.IsNullOrEmpty(authRequestId))
                                {
                                    await RevokeAuthSession(endpoint, authRequestId);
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
                                endpoint.RuntimeConfig.AuthMethod = NetAuthMethodOption.Plain;
                                endpoint.RuntimeConfig.AuthUsername = username;
                                endpoint.RuntimeConfig.AuthPassword = password;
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
                                await UpdateApiEndpointRuntimeConfigAsync(endpoint, userInfo);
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
            var revokeTask = Online.Machine.AuthRevokeAsync(endpoint, authId);
            while (!revokeTask.IsCompleted)
            {
                await UniTask.Yield();
            }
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
