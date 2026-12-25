#if GODOT
using Mathf = System.Math;
using TextMeshProUGUI = MajdataPlay.GodotPlayer.SceneText;
using TextMeshPro = MajdataPlay.GodotPlayer.SceneText;
using Color = MajdataPlay.GodotPlayer.LedColor;
using Cysharp.Text;
#else
using Cysharp.Text;
using Cysharp.Threading.Tasks;
#endif
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game;
using MajSimai;
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
#if !GODOT
using TMPro;
using UnityEngine;
using UnityEngine.UI;
#endif

namespace MajdataPlay.Scenes.Practice
{
#nullable enable
#if GODOT
    /// <summary>Runs the source range, playback-speed and input controller on a Godot preview.</summary>
    internal sealed class PracticeManager : IUiInputRoot, IDisposable
#else
    public class PracticeManager : MonoBehaviour, IUiInputRoot
#endif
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
#if GODOT
        /// <summary>The converted graph rectangle.</summary>
        private readonly Godot.Control chartAnalyzer;

        /// <summary>The authored range highlight.</summary>
        private readonly Godot.Control selectionBox;

        /// <summary>The authored progress fill.</summary>
        private readonly Godot.Control progress;
#else
        public ChartVisualDisplayer chartAnalyzer;
        public RectTransform selectionBox;
#endif
        public TextMeshProUGUI timeText;
        public TextMeshProUGUI rTimeText;
#if !GODOT
        public Slider progress;
#endif

        private const string TIME_STRING = "{0}:{1:00}.{2:000}";

        private float _startTime = 0;
        private float _endTime = 0;
        private float _totalTime = 0;
        private InputRepeatState _playbackSpeedInput;
        private AudioSampleWrap? _audioTrack = AudioSampleWrap.Empty;

#if !GODOT
        [SerializeField]
#endif
        private TextMeshProUGUI _playbackSpeedTitle;

#if !GODOT
        [SerializeField]
#endif
        private TextMeshPro _playbackSpeedValue;

#if !GODOT
        private CancellationTokenSource cts = new CancellationTokenSource();

#endif
        private int _practiceCount = 114514;
        private float _step = 0.2f;
        private float _playbackSpeed = 1f;

        private bool _isInited = false;
        private bool _isExited = false;

        private GameInfo _gameInfo;
        private SimaiFile _simaiFile;

#if GODOT
        /// <summary>Binds the exported practice controls to the loaded source track and chart.</summary>
        /// <param name="display">Main canvas in the converted scene.</param>
        /// <param name="info">The active practice round.</param>
        /// <param name="track">Seekable song preview.</param>
        /// <param name="file">The selected simai file, including its original audio offset.</param>
        internal PracticeManager(Godot.Control display, GameInfo info, AudioSampleWrap track, SimaiFile file)
        {
            Majdata<PracticeManager>.Instance = this;
            _gameInfo = info;
            _simaiFile = file;
            _audioTrack = track;
            _totalTime = (float)track.Length.TotalSeconds;
            startTimeText = new TextMeshProUGUI(display.GetNode<Godot.Label>("Text (TMP) (2)"));
            endTimeText = new TextMeshProUGUI(display.GetNode<Godot.Label>("Text (TMP) (3)"));
            timeText = new TextMeshProUGUI(display.GetNode<Godot.Label>("Time/TimeText"));
            rTimeText = new TextMeshProUGUI(display.GetNode<Godot.Label>("Time/RTimeText"));
            chartAnalyzer = display.GetNode<Godot.Control>("Image/ChartAnalyzer");
            selectionBox = chartAnalyzer.GetNode<Godot.Control>("Image");
            progress = display.GetNode<Godot.Control>("Time/Progress/Fill Area/Fill");
            _playbackSpeedTitle = new TextMeshProUGUI(display.GetNode<Godot.Label>("PlaybackSpeed/Title"));
            _playbackSpeedValue = new TextMeshPro(display.GetNode<Godot.Label>("PlaybackSpeed/Value"));
#else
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
#endif
            _gameInfo.PracticeCount = _practiceCount;
            _playbackSpeed = MajEnv.SystemSettings.Mod.PlaybackSpeed;
            _playbackSpeedTitle.text = "MAJSETTING_PROPERTY_PlaybackSpeed".i18n();
            _playbackSpeedValue.text = ZString.Format("{0:F2}", _playbackSpeed);
#if !GODOT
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
#else
            {
#endif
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
#if !GODOT || GODOT_PC
            CabinetLed.SetAllLight(Color.white);
            CabinetLed.SetButtonLight(Color.green, 3);
            CabinetLed.SetButtonLight(Color.red, 4);
#endif
            MajInstances.SceneSwitcher.FadeOut();
            _playbackSpeedInput.SuppressUntilRelease();
            _isInited = true;
        }
#if !GODOT
        private void OnEnable()
        {
            UiInputRouter.Register(this);
        }

        private void OnDisable()
        {
            UiInputRouter.Unregister(this);
        }

#endif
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

#if GODOT
        /// <summary>Updates the preview highlight, time labels and loop point.</summary>
        internal void Update()
#else
        private void Update()
#endif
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
#if GODOT
            var anarect = (width: chartAnalyzer.Size.X, height: chartAnalyzer.Size.Y);
#else
            var anarect = chartAnalyzer.GetComponent<RectTransform>().rect;
#endif
            var x = (_startTime - _simaiFile.Offset) / _totalTime * anarect.width;
            var width = (_endTime - _startTime) / _totalTime * anarect.width;

            startTimeText.text = ZString.Format(TIME_STRING, start.Minutes, start.Seconds, start.Milliseconds);
            endTimeText.text = ZString.Format(TIME_STRING, end.Minutes, end.Seconds, end.Milliseconds);
#if GODOT
            selectionBox.Size = new Godot.Vector2((float)width, anarect.height);
            selectionBox.Position = new Godot.Vector2((float)x, 0);
#else
            selectionBox.sizeDelta = new Vector2((float)width, anarect.height);
            selectionBox.anchoredPosition = new Vector2((float)x, 0);

#endif
            var audioLen = _audioTrack!.Length;
            var current = TimeSpan.FromSeconds(_audioTrack.CurrentSec - _simaiFile.Offset);
            var remaining = audioLen - current;
            timeText.text = ZString.Format(TIME_STRING, current.Minutes, current.Seconds, current.Milliseconds);
            rTimeText.text = ZString.Format(TIME_STRING, remaining.Minutes, remaining.Seconds, remaining.Milliseconds);
            var fraction = ((float)(current.TotalMilliseconds / audioLen.TotalMilliseconds)).Clamp(0, 1);
#if GODOT
            progress.AnchorRight = fraction;
#else
            progress.value = fraction;
#endif
        }
#if GODOT
        /// <summary>Releases the Godot preview when its scene is removed.</summary>
        public void Dispose()
#else
        private void OnDestroy()
#endif
        {
            if (ReferenceEquals(Majdata<PracticeManager>.Instance, this))
            {
                Majdata<PracticeManager>.Free();
            }
            CancelInput();
#if GODOT
            if (_audioTrack is GodotPlayer.GodotAudioSample)
            {
                _audioTrack.Dispose();
            }
            else
            {
                _audioTrack?.Stop();
            }
#else
            cts?.Cancel();
            InputManager.TouchButtonRingEdge = 5.4f;
            _audioTrack?.Stop();
            MajEnv.UserSettings.Touch.TouchSimulationRadius = _touchSimulationRadius;
#endif
            _audioTrack = null;
            _isExited = true;
        }
    }
}
