using Cysharp.Text;
using Cysharp.Threading.Tasks;
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game;
using MajSimai;
using System;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MajdataPlay.Scenes.Practice
{
#nullable enable
    public class PracticeManager : MonoBehaviour, IUiInputRoot
    {
        /// <inheritdoc/>
        MajScenes IUiInputRoot.InputScene => MajScenes.Practice;

        /// <summary>Input actions owned by this view.</summary>
        private readonly PracticeInputActions _actions = new();

        /// <summary>Tracks how long the start-time decrease sensor has been held.</summary>
        private UiHoldState _startDecreaseHold;

        /// <summary>Tracks how long the start-time increase sensor has been held.</summary>
        private UiHoldState _startIncreaseHold;

        /// <summary>Tracks how long the end-time decrease sensor has been held.</summary>
        private UiHoldState _endDecreaseHold;

        /// <summary>Tracks how long the end-time increase sensor has been held.</summary>
        private UiHoldState _endIncreaseHold;

        public TextMeshProUGUI startTimeText;
        public TextMeshProUGUI endTimeText;
        public ChartVisualDisplayer chartAnalyzer;
        public RectTransform selectionBox;
        public TextMeshProUGUI timeText;
        public TextMeshProUGUI rTimeText;
        public Slider progress;

        private const string TIME_STRING = "{0}:{1:00}.{2:000}";

        private float _startTime = 0;
        private float _endTime = 0;
        private float _totalTime = 0;
        private InputRepeatState _playbackSpeedInput;
        private AudioSampleWrap? _audioTrack = AudioSampleWrap.Empty;

        [SerializeField]
        private TextMeshProUGUI _playbackSpeedTitle;

        [SerializeField]
        private TextMeshPro _playbackSpeedValue;

        private int _practiceCount = 114514;
        private float _step = 0.2f;
        private float _playbackSpeed = 1f;

        private bool _isInited = false;
        private bool _isExited = false;

        private GameInfo _gameInfo;

        private float _touchSimulationRadius = 0f;

        private void Awake()
        {
            Majdata<PracticeManager>.Instance = this;
            InputManager.TouchButtonRingEdge = 4.8f;
            _touchSimulationRadius = MajEnv.UserSettings.Touch.TouchSimulationRadius;
            MajEnv.UserSettings.Touch.TouchSimulationRadius = 0;
        }
        private void Start()
        {
            _gameInfo = Majdata<GameInfo>.Instance!;
            _gameInfo.PracticeCount = _practiceCount;
            _playbackSpeed = MajEnv.SystemSettings.Mod.PlaybackSpeed;
            _playbackSpeedTitle.text = "MAJSETTING_PROPERTY_PlaybackSpeed".i18n();
            _playbackSpeedValue.text = ZString.Format("{0:F2}", _playbackSpeed);
            InitAsync().Forget();
        }
        /// <summary>Loads the playable chart and aligns the selection with the audio timeline.</summary>
        /// <returns>A scene-bound initialization operation.</returns>
        private async UniTaskVoid InitAsync()
        {
            var token = destroyCancellationToken;
            var songinfo = _gameInfo.Charts[0];
            var levelIndex = (int)_gameInfo.CurrentLevel;
            await using (UniTask.ReturnToMainThread())
            {
                await UniTask.SwitchToThreadPool();
                await songinfo.PreloadAsync(token: token);
                var audioTrack = await songinfo.GetAudioTrackAsync(token: token);
                var simaiFile = await songinfo.GetMaidataAsync(true, token: token);
                var maidata = simaiFile.Charts[levelIndex].Fumen;

                if (string.IsNullOrEmpty(maidata))
                {
                    await UniTask.SwitchToMainThread(token);
                    token.ThrowIfCancellationRequested();
                    MajInstances.SceneSwitcher.SwitchScene("List", false);
                    return;
                }

                var chart = await SimaiParser.ParseChartAsync(songinfo.Levels[levelIndex], songinfo.Designers[levelIndex], maidata);
                await UniTask.SwitchToMainThread(token);
                token.ThrowIfCancellationRequested();
                _audioTrack = audioTrack;
                _totalTime = (float)audioTrack.Length.TotalSeconds;
                // TimeRange and the transport use audio seconds. Only note timings need the chart offset.
                chartAnalyzer.SetSimaiChart(chart, offset: simaiFile.Offset, length: _totalTime);
                var range = _gameInfo.TimeRange;
                _startTime = Mathf.Clamp((float)(range?.Start ?? simaiFile.Offset), 0f, _totalTime);
                _endTime = Mathf.Clamp((float)(range?.End ?? _totalTime), _startTime, _totalTime);
            }
            token.ThrowIfCancellationRequested();
            var bgmSFX = MajInstances.AudioManager.GetSFX("bgm_select.mp3");
            if (bgmSFX.IsPlaying)
            {
                bgmSFX.Stop();
            }
            _audioTrack.Play();
            _audioTrack.CurrentSec = _startTime;
            _audioTrack.Volume = MajEnv.UserSettings.Volume.BGM;
            CabinetLed.SetAllLight(Color.white);
            CabinetLed.SetButtonLight(Color.green, 3);
            CabinetLed.SetButtonLight(Color.red, 4);
            MajInstances.SceneSwitcher.FadeOut();
            _playbackSpeedInput.SuppressUntilRelease();
            _isInited = true;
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
            CancelInput();
        }

        /// <summary>Processes the sampled confirm, back, range, speed and hold actions.</summary>
        /// <param name="context">The active input dispatch.</param>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            var frame = context.Frame;
            if (!_isInited || _isExited || _audioTrack is null || !frame.IsValid)
            {
                return;
            }
            var confirm = context.TryConsume(_actions.Confirm, UiTrigger.ClickCompleted);
            var back = context.TryConsume(_actions.Back, UiTrigger.ClickCompleted);
            if (confirm && _startTime < _endTime)
            {
                _isExited = true;
                _gameInfo.TimeRange = new Range<double>(_startTime, _endTime);
                MajEnv.SystemSettings.Mod.PlaybackSpeed = _playbackSpeed;
                MajInstances.SceneSwitcher.SwitchScene("Game", false);
                return;
            }
            if (back)
            {
                _isExited = true;
                MajEnv.SystemSettings.Mod.PlaybackSpeed = 1;
                MajInstances.SceneSwitcher.SwitchScene("List", false);
                return;
            }

            var startDecrease = context.Read(_actions.StartDecrease);
            var startIncrease = context.Read(_actions.StartIncrease);
            var endDecrease = context.Read(_actions.EndDecrease);
            var endIncrease = context.Read(_actions.EndIncrease);

            if (startDecrease.PressedThisFrame)
            {
                _startTime = Mathf.Clamp(_startTime - 0.2f, 0, _totalTime);
                _audioTrack.CurrentSec = _startTime;
            }
            else if (startIncrease.PressedThisFrame)
            {
                _startTime = Mathf.Clamp(_startTime + 0.2f, 0, _endTime);
                _audioTrack.CurrentSec = _startTime;
            }
            else if (endDecrease.PressedThisFrame)
            {
                _endTime = Mathf.Clamp(_endTime - 0.2f, _startTime, _totalTime);
                _audioTrack.CurrentSec = _endTime;
            }
            else if (endIncrease.PressedThisFrame)
            {
                _endTime = Mathf.Clamp(_endTime + 0.2f, 0, _totalTime);
                _audioTrack.CurrentSec = _endTime;
            }

            var needUpdatePBSValue = false;
            var increaseSpeedPressed = context.TryConsume(_actions.SpeedIncrease, UiTrigger.Held);
            var decreaseSpeedPressed = context.TryConsume(_actions.SpeedDecrease, UiTrigger.Held);
            var iterationSpeed = MajEnv.SystemSettings.Common.MenuOptionIterationSpeed;
            var repeatInterval = 1f / (iterationSpeed is 0 ? 15 : iterationSpeed);
            if (_playbackSpeedInput.Update(
                increaseSpeedPressed,
                decreaseSpeedPressed,
                MajTimeline.DeltaTime,
                0.4f,
                repeatInterval,
                0f,
                out var speedDirection))
            {
                _playbackSpeed += speedDirection * 0.01f;
                needUpdatePBSValue = true;
            }
            _playbackSpeed = Mathf.Max(_playbackSpeed, 0.01f);
            if (needUpdatePBSValue)
            {
                _playbackSpeed = MathF.Round(_playbackSpeed, 2);
                _playbackSpeedValue.text = ZString.Format("{0:F2}", _playbackSpeed);
            }
            var pressTime = Mathf.Max(
                Mathf.Max(
                    AdvanceHold(ref _startDecreaseHold, startDecrease.IsPressed),
                    AdvanceHold(ref _startIncreaseHold, startIncrease.IsPressed)),
                Mathf.Max(
                    AdvanceHold(ref _endDecreaseHold, endDecrease.IsPressed),
                    AdvanceHold(ref _endIncreaseHold, endIncrease.IsPressed)));
            if (pressTime < 0.5f)
            {
                return;
            }
            var ratio = pressTime switch
            {
                > 4 => 128,
                > 3 => 64,
                > 2 => 32,
                > 1 => 16,
                > 0.5f => 8,
                _ => 0
            };
            ref var value = ref Unsafe.NullRef<float>();
            var direction = 0;
            var minValue = 0f;
            var maxValue = 0f;
            if (startDecrease.IsPressed)
            {
                value = ref _startTime;
                direction = -1;
                maxValue = _endTime;
                minValue = 0;
            }
            else if (startIncrease.IsPressed)
            {
                value = ref _startTime;
                direction = 1;
                maxValue = _endTime;
                minValue = 0;
            }
            else if (endDecrease.IsPressed)
            {
                value = ref _endTime;
                direction = -1;
                maxValue = _totalTime;
                minValue = _startTime;
            }
            else if (endIncrease.IsPressed)
            {
                value = ref _endTime;
                direction = 1;
                maxValue = _totalTime;
                minValue = _startTime;
            }
            else
            {
                return;
            }
            var deltaTime = MajTimeline.DeltaTime;
            if (float.IsFinite(deltaTime) && deltaTime > 0f)
            {
                value = (value + (_step * deltaTime * ratio * direction)).Clamp(minValue, maxValue);
            }

            _audioTrack.CurrentSec = value;
            _audioTrack.Play();
        }

        /// <summary>Advances one directional hold timer with the current timeline delta.</summary>
        /// <param name="hold">The hold state to advance.</param>
        /// <param name="isPressed">Whether the direction is held.</param>
        /// <returns>The held duration after the update.</returns>
        private static float AdvanceHold(ref UiHoldState hold, bool isPressed)
        {
            return hold.Advance(isPressed, MajTimeline.DeltaTime);
        }

        /// <summary>Cancels every input binding and repeat timer owned by this manager.</summary>
        private void CancelInput()
        {
            _actions.CancelAll();
            _playbackSpeedInput.Reset();
            _startDecreaseHold.Cancel();
            _startIncreaseHold.Cancel();
            _endDecreaseHold.Cancel();
            _endIncreaseHold.Cancel();
        }

        private void Update()
        {
            if (!_isInited || _isExited || _audioTrack is null)
            {
                return;
            }
            UpdateSBTextMeshProUGUI();

            var currentSec = _audioTrack.CurrentSec;

            if (currentSec > _endTime)
            {
                _audioTrack.CurrentSec = _startTime;
            }
        }
        /// <summary>Shows the selection and playhead on the audio timeline used for seeking.</summary>
        private void UpdateSBTextMeshProUGUI()
        {
            var start = TimeSpan.FromSeconds(_startTime);
            var end = TimeSpan.FromSeconds(_endTime);
            var rect = chartAnalyzer.GetComponent<RectTransform>().rect;
            var pixelsPerSecond = _totalTime > 0f ? rect.width / _totalTime : 0f;
            startTimeText.text = ZString.Format(TIME_STRING, start.Minutes, start.Seconds, start.Milliseconds);
            endTimeText.text = ZString.Format(TIME_STRING, end.Minutes, end.Seconds, end.Milliseconds);
            selectionBox.sizeDelta = new Vector2((_endTime - _startTime) * pixelsPerSecond, rect.height);
            selectionBox.anchoredPosition = new Vector2(_startTime * pixelsPerSecond, 0f);

            var track = _audioTrack!;
            var length = track.Length.TotalSeconds;
            var position = Math.Clamp(track.CurrentSec, 0d, length);
            var current = TimeSpan.FromSeconds(position);
            var remaining = TimeSpan.FromSeconds(length - position);
            timeText.text = ZString.Format(TIME_STRING, current.Minutes, current.Seconds, current.Milliseconds);
            rTimeText.text = ZString.Format(TIME_STRING, remaining.Minutes, remaining.Seconds, remaining.Milliseconds);
            progress.value = length > 0d ? (float)(position / length) : 0f;
        }
        private void OnDestroy()
        {
            if (ReferenceEquals(Majdata<PracticeManager>.Instance, this))
            {
                Majdata<PracticeManager>.Free();
            }
            CancelInput();
            InputManager.TouchButtonRingEdge = 5.4f;
            _audioTrack?.Stop();
            _audioTrack = null;
            MajEnv.UserSettings.Touch.TouchSimulationRadius = _touchSimulationRadius;
            _isExited = true;
        }
    }
}
