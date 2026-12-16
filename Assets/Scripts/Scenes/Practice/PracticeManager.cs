using Cysharp.Text;
using Cysharp.Threading.Tasks;
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game;
using MajSimai;
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MajdataPlay.Scenes.Practice
{
#nullable enable
    public class PracticeManager : MonoBehaviour
    {
        /// <summary>Gets the enabled manager instance that receives the current scene's input frames.</summary>
        internal static PracticeManager? Active { get; private set; }

        /// <summary>The confirm action over the physical A4 button.</summary>
        private readonly UiActionBinding _confirmInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A4);

        /// <summary>The back action over the physical A5 button.</summary>
        private readonly UiActionBinding _backInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A5);

        /// <summary>The start-time decrease action on the A6 sensor.</summary>
        private readonly UiActionBinding _startDecreaseInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.A6);

        /// <summary>The start-time increase action on the B5 sensor.</summary>
        private readonly UiActionBinding _startIncreaseInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.B5);

        /// <summary>The end-time decrease action on the B4 sensor.</summary>
        private readonly UiActionBinding _endDecreaseInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.B4);

        /// <summary>The end-time increase action on the A3 sensor.</summary>
        private readonly UiActionBinding _endIncreaseInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.A3);

        /// <summary>The playback-speed increase action on the E2 and B2 sensors.</summary>
        private readonly UiActionBinding _speedIncreaseInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.E2, SensorArea.B2);

        /// <summary>The playback-speed decrease action on the E8 and B7 sensors.</summary>
        private readonly UiActionBinding _speedDecreaseInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.E8, SensorArea.B7);

        /// <summary>The frame number of the last dispatched input frame.</summary>
        private ulong _lastInputFrame;

        /// <summary>The input generation of the last dispatched input frame.</summary>
        private uint _lastInputGeneration;

        /// <summary>Whether an input frame has been dispatched to this manager.</summary>
        private bool _hasInputFrame;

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

        private CancellationTokenSource cts = new CancellationTokenSource();

        private int _practiceCount = 114514;
        private float _step = 0.2f;
        private float _playbackSpeed = 1f;

        private bool _isInited = false;
        private bool _isExited = false;

        private GameInfo _gameInfo;
        private SimaiFile _simaiFile;

        private float _touchSimulationRadius = 0f;

        private void Awake()
        {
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
        private async UniTaskVoid InitAsync()
        {
            await using (UniTask.ReturnToMainThread())
            {
                await UniTask.SwitchToThreadPool();
                var songinfo = _gameInfo.Charts.FirstOrDefault();

                _ = _gameInfo.Levels.FirstOrDefault();
                await songinfo.PreloadAsync();
                _audioTrack = await songinfo.GetAudioTrackAsync();
                _totalTime = (float)_audioTrack.Length.TotalSeconds;
                _simaiFile = await songinfo.GetMaidataAsync(true);
                var levelIndex = (int)_gameInfo.CurrentLevel;
                var maidata = _simaiFile.Charts[levelIndex].Fumen;

                if (string.IsNullOrEmpty(maidata))
                {
                    await UniTask.SwitchToMainThread();
                    MajInstances.SceneSwitcher.SwitchScene("List", false);
                    return;
                }

                var chart = await SimaiParser.ParseChartAsync(songinfo.Levels[levelIndex], songinfo.Designers[levelIndex], maidata);
                await UniTask.SwitchToMainThread();
                chartAnalyzer.SetSimaiChart(chart, 0, _totalTime);
                if (_gameInfo.TimeRange is not null)
                {
                    _startTime = (float)_gameInfo.TimeRange.Value.Start;
                    _endTime = (float)_gameInfo.TimeRange.Value.End;

                }
                else
                {
                    _startTime = _simaiFile.Offset;
                    _endTime = _totalTime;
                }
            }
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
        /// <summary>Registers this manager as the receiver for the Practice scene.</summary>
        private void OnEnable()
        {
            Active = this;
        }

        /// <summary>Unregisters this manager and cancels its pending input actions.</summary>
        private void OnDisable()
        {
            if (ReferenceEquals(Active, this))
            {
                Active = null;
            }
            CancelInput();
            _hasInputFrame = false;
        }

        /// <summary>Processes the sampled confirm, back, range, speed and hold actions.</summary>
        /// <param name="frame">The published input frame.</param>
        internal void OnPreUpdate(in UiInputFrame frame)
        {
            if (!_isInited || _isExited || _audioTrack is null || !frame.IsValid)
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

            var btnA4State = _confirmInput.Sample(frame);
            var btnA5State = _backInput.Sample(frame);
            if (btnA4State.ClickCompletedThisFrame && _startTime < _endTime)
            {
                _isExited = true;
                _gameInfo.TimeRange = new Range<double>(_startTime, _endTime);
                MajEnv.SystemSettings.Mod.PlaybackSpeed = _playbackSpeed;
                MajInstances.SceneSwitcher.SwitchScene("Game", false);
                return;
            }
            if (btnA5State.ClickCompletedThisFrame)
            {
                _isExited = true;
                MajEnv.SystemSettings.Mod.PlaybackSpeed = 1;
                MajInstances.SceneSwitcher.SwitchScene("List", false);
                return;
            }

            // Start Time "<"
            var e6State = _startDecreaseInput.Sample(frame);
            // Start Time ">"
            var b5State = _startIncreaseInput.Sample(frame);
            // End Time "<"
            var b4State = _endDecreaseInput.Sample(frame);
            // End Time ">"
            var e4State = _endIncreaseInput.Sample(frame);
            //Playback Speed "<"
            var e8State = _speedDecreaseInput.Sample(frame);
            //Playback Speed ">"
            var e2State = _speedIncreaseInput.Sample(frame);

            if (e6State.PressedThisFrame)
            {
                _startTime = Mathf.Clamp(_startTime - 0.2f, 0, _totalTime);
                _audioTrack.CurrentSec = _startTime;
            }
            else if (b5State.PressedThisFrame)
            {
                _startTime = Mathf.Clamp(_startTime + 0.2f, 0, _endTime);
                _audioTrack.CurrentSec = _startTime;
            }
            else if (b4State.PressedThisFrame)
            {
                _endTime = Mathf.Clamp(_endTime - 0.2f, _startTime, _totalTime);
                _audioTrack.CurrentSec = _endTime;
            }
            else if (e4State.PressedThisFrame)
            {
                _endTime = Mathf.Clamp(_endTime + 0.2f, 0, _totalTime);
                _audioTrack.CurrentSec = _endTime;
            }

            var needUpdatePBSValue = false;
            var increaseSpeedPressed = e2State.IsPressed;
            var decreaseSpeedPressed = e8State.IsPressed;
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
                    AdvanceHold(ref _startDecreaseHold, e6State.IsPressed),
                    AdvanceHold(ref _startIncreaseHold, b5State.IsPressed)),
                Mathf.Max(
                    AdvanceHold(ref _endDecreaseHold, b4State.IsPressed),
                    AdvanceHold(ref _endIncreaseHold, e4State.IsPressed)));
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
            if (e6State.IsPressed)
            {
                value = ref _startTime;
                direction = -1;
                maxValue = _endTime;
                minValue = 0;
            }
            else if (b5State.IsPressed)
            {
                value = ref _startTime;
                direction = 1;
                maxValue = _endTime;
                minValue = 0;
            }
            else if (b4State.IsPressed)
            {
                value = ref _endTime;
                direction = -1;
                maxValue = _totalTime;
                minValue = _startTime;
            }
            else if (e4State.IsPressed)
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
            _confirmInput.Cancel();
            _backInput.Cancel();
            _startDecreaseInput.Cancel();
            _startIncreaseInput.Cancel();
            _endDecreaseInput.Cancel();
            _endIncreaseInput.Cancel();
            _speedIncreaseInput.Cancel();
            _speedDecreaseInput.Cancel();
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
        private void UpdateSBTextMeshProUGUI()
        {
            var start = TimeSpan.FromSeconds(_startTime - _simaiFile.Offset);
            var end = TimeSpan.FromSeconds(_endTime - _simaiFile.Offset);
            var anarect = chartAnalyzer.GetComponent<RectTransform>().rect;
            var x = (_startTime - _simaiFile.Offset) / _totalTime * anarect.width;
            var width = (_endTime - _startTime) / _totalTime * anarect.width;

            startTimeText.text = ZString.Format(TIME_STRING, start.Minutes, start.Seconds, start.Milliseconds);
            endTimeText.text = ZString.Format(TIME_STRING, end.Minutes, end.Seconds, end.Milliseconds);
            selectionBox.sizeDelta = new Vector2((float)width, anarect.height);
            selectionBox.anchoredPosition = new Vector2((float)x, 0);

            var audioLen = _audioTrack.Length;
            var current = TimeSpan.FromSeconds(_audioTrack.CurrentSec - _simaiFile.Offset);
            var remaining = audioLen - current;
            timeText.text = ZString.Format(TIME_STRING, current.Minutes, current.Seconds, current.Milliseconds);
            rTimeText.text = ZString.Format(TIME_STRING, remaining.Minutes, remaining.Seconds, remaining.Milliseconds);
            progress.value = ((float)(current.TotalMilliseconds / audioLen.TotalMilliseconds)).Clamp(0, 1);
        }
        private void OnDestroy()
        {
            if (ReferenceEquals(Active, this))
            {
                Active = null;
            }
            CancelInput();
            cts?.Cancel();
            InputManager.TouchButtonRingEdge = 5.4f;
            _audioTrack?.Stop();
            _audioTrack = null;
            MajEnv.UserSettings.Touch.TouchSimulationRadius = _touchSimulationRadius;
            _isExited = true;
        }
    }
}
