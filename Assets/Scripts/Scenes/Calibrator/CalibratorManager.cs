#if GODOT
using MajdataPlay.GodotPlayer;
using MajdataPlay.IO;
using MajdataPlay.Timer;
using System;
using TextMeshProUGUI = MajdataPlay.GodotPlayer.SceneText;
#else
using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.Timer;
using MajdataPlay.Utils;
using System;
using TMPro;
using UnityEngine;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Calibrator
{
#if GODOT
    /// <summary>Runs the source timing and input logic on the converted Godot scene.</summary>
    internal sealed class CalibratorManager : IUiInputRoot, IDisposable
#else
    internal sealed class CalibratorManager : MonoBehaviour, IUiInputRoot
#endif
    {
        /// <inheritdoc/>
        MajScenes IUiInputRoot.InputScene => MajScenes.Calibrator;

        /// <summary>The exit action over the physical and touch A5 controls.</summary>
        private readonly UiActionBinding _exitInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A5, SensorArea.A5);

        const string CALIBRATION_AUDIO_FILE_NAME = "calibrate.ogg";
        const string SETTINGS_BACKGROUND_MUSIC = "bgm_select.mp3";
        const string EMPTY_OFFSET = "--";
        const string AVERAGE_PREFIX = "平均延迟: ";
        readonly static double[] _beatTimesMs = { 1000d, 3000d, 5000d, 7000d };

#if GODOT
        /// <summary>Godot publishes a button-down event through the same frame as the exit gesture.</summary>
        private readonly UiActionBinding _tap = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A4);

        /// <summary>The source average display.</summary>
        private readonly TextMeshProUGUI _avgOffset;

        /// <summary>The source per-beat displays in chronological order.</summary>
        private readonly TextMeshProUGUI[] _labels;
#else
        [SerializeField] TextMeshProUGUI _avgOffset = null!;
        [SerializeField] TextMeshProUGUI _offset1 = null!;
        [SerializeField] TextMeshProUGUI _offset2 = null!;
        [SerializeField] TextMeshProUGUI _offset3 = null!;
        [SerializeField] TextMeshProUGUI _offset4 = null!;

#endif
        readonly double[] _offsetsMs = new double[_beatTimesMs.Length];
        AudioSampleWrap _calibrationAudio = AudioSampleWrap.Empty;
        MajTimer _timer;
        bool _isAudioReady;
        bool _isStartPending;
        bool _isCalibrating;
        bool _isExited;
        bool _isSettingsBackgroundMusicPaused;
        int _hitIndex;

#if GODOT
        /// <summary>Gets the four source result labels.</summary>
        private Span<TextMeshProUGUI> OffsetLabels => _labels;

        /// <summary>Binds the authored labels and decodes the existing calibration sample.</summary>
        /// <param name="display">The main display of the converted calibration scene.</param>
        internal CalibratorManager(Godot.Control display)
        {
            _avgOffset = new TextMeshProUGUI(display.GetNode<Godot.Label>("AvgOffset"));
            _labels = new TextMeshProUGUI[_beatTimesMs.Length];
            for (var i = 0; i < _labels.Length; i++)
            {
                _labels[i] = new TextMeshProUGUI(display.GetNode<Godot.Label>($"Offset{i + 1}"));
            }
            ResetResults();
            if (AudioManager.UsesGodotMixer)
            {
                _calibrationAudio = new GodotAudioSample(display, CALIBRATION_AUDIO_FILE_NAME);
            }
            else if (MajEnv.AssetsDirectory.FindFileAt("SFX/" + CALIBRATION_AUDIO_FILE_NAME) is { } audioFile)
            {
                _calibrationAudio = MajInstances.AudioManager.LoadMusic(audioFile.Location, normalize: false);
            }
            _calibrationAudio.SetVolume(1f);
            _isAudioReady = !_calibrationAudio.IsEmpty;
            Majdata<CalibratorManager>.Instance = this;
        }
#else
        Span<TextMeshProUGUI> OffsetLabels => new[] { _offset1, _offset2, _offset3, _offset4 };

        void Awake()
        {
            Majdata<CalibratorManager>.Instance = this;
            ResetResults();
            LoadCalibrationAudioAsync().Forget();
        }

        private void OnEnable()
        {
            UiInputRouter.Register(this);
            InputManager.BindArea(OnCalibrationAreaDown, ButtonZone.A4);
        }

        private void OnDisable()
        {
            InputManager.UnbindArea(OnCalibrationAreaDown, ButtonZone.A4);
            UiInputRouter.Unregister(this);
        }

#endif
        /// <inheritdoc/>
        void IUiInputHandler.CancelInput()
        {
            _isStartPending = false;
            _exitInput.Cancel();
        }

#if GODOT
        /// <summary>Processes the source A4 down event after the cabinet frame has been published.</summary>
        private void OnCalibrationAreaDown()
        {
#else
        async UniTaskVoid LoadCalibrationAudioAsync()
        {
            try
            {
                var audioFile = MajEnv.AssetsDirectory.FindFileAt($"SFX/{CALIBRATION_AUDIO_FILE_NAME}");
                if (audioFile is null)
                {
                    MajDebug.LogError($"[Audio Calibration] Audio file not found: SFX/{CALIBRATION_AUDIO_FILE_NAME}");
                    return;
                }
                _calibrationAudio = await MajInstances.AudioManager.LoadMusicAsync(audioFile.Location, normalize: false);
                if (_calibrationAudio.IsEmpty)
                {
                    MajDebug.LogError($"[Audio Calibration] Failed to load: {audioFile.Location}");
                    return;
                }

                _calibrationAudio.SetVolume(1f);
                _isAudioReady = true;
                if (_isStartPending)
                {
                    StartCalibration();
                }
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
        }

        void OnCalibrationAreaDown(object? sender, InputEventArgs e)
        {
            if (!e.IsDown || _isExited || !UiInputRouter.IsCurrentRoot(this))
            {
                return;
            }

#endif
            if (!_isCalibrating)
            {
                StartCalibration();
                return;
            }

            var hitTimeMs = _timer.UnscaledElapsedMilliseconds;
            if (hitTimeMs < 500d || _hitIndex >= _beatTimesMs.Length)
            {
                return;
            }

            var offsetMs = hitTimeMs - _beatTimesMs[_hitIndex];
            _offsetsMs[_hitIndex] = offsetMs;
            OffsetLabels[_hitIndex].text = FormatSignedInteger(offsetMs);
            _hitIndex++;

            if (_hitIndex == _beatTimesMs.Length)
            {
                FinishCalibration();
            }
        }

        void StartCalibration()
        {
            ResetResults();
            if (!_isAudioReady)
            {
                _isStartPending = true;
                return;
            }

            _isStartPending = false;
            _isCalibrating = true;
            PauseSettingsBackgroundMusic();
            _calibrationAudio.PlayOneShot();
            _timer = MajTimeline.CreateTimer();
        }

        void FinishCalibration()
        {
            _isCalibrating = false;
            var sum = 0d;
            foreach (var offset in _offsetsMs)
            {
                sum += offset;
            }
            _avgOffset.text = AVERAGE_PREFIX + FormatSignedInteger(sum / _offsetsMs.Length) + "ms";
            ResumeSettingsBackgroundMusic();
        }

        void ResetResults()
        {
            _hitIndex = 0;
            Array.Clear(_offsetsMs, 0, _offsetsMs.Length);
            foreach (var label in OffsetLabels)
            {
                label.text = EMPTY_OFFSET;
            }
            _avgOffset.text = string.Empty;
        }

        static string FormatSignedInteger(double milliseconds)
        {
            var rounded = (int)Math.Round(milliseconds, MidpointRounding.AwayFromZero);
            return rounded.ToString("+0;-0;+0");
        }

#if GODOT
        /// <summary>Resumes menu music when the sample finishes without four taps.</summary>
        internal void Update()
#else
        void Update()
#endif
        {
            if (_isExited)
            {
                return;
            }
            if (_isCalibrating && !_calibrationAudio.IsPlaying)
            {
                _isCalibrating = false;
                ResumeSettingsBackgroundMusic();
            }
        }

        /// <summary>Processes the sampled exit action after the input frame has been published.</summary>
        /// <param name="context">The active input dispatch.</param>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            var frame = context.Frame;
            if (_isExited || !frame.IsValid)
            {
                return;
            }
#if GODOT
            if (context.TryConsume(_tap, UiTrigger.Pressed))
            {
                OnCalibrationAreaDown();
            }
#endif
            if (context.TryConsume(_exitInput, UiTrigger.ClickCompleted))
            {
                _isExited = true;
                _isCalibrating = false;
                _calibrationAudio.Stop();
                ResumeSettingsBackgroundMusic();
                MajInstances.SceneSwitcher.SwitchScene("Setting");
            }
        }

#if GODOT
        /// <summary>Releases the sample when the converted scene exits.</summary>
        public void Dispose()
#else
        void OnDestroy()
#endif
        {
            if (ReferenceEquals(Majdata<CalibratorManager>.Instance, this))
            {
                Majdata<CalibratorManager>.Free();
            }
            _calibrationAudio.Dispose();
        }

        void PauseSettingsBackgroundMusic()
        {
            var backgroundMusic = MajInstances.AudioManager.GetSFX(SETTINGS_BACKGROUND_MUSIC);
            if (!backgroundMusic.IsPlaying)
            {
                return;
            }
            backgroundMusic.Pause();
            _isSettingsBackgroundMusicPaused = true;
        }

        void ResumeSettingsBackgroundMusic()
        {
            if (!_isSettingsBackgroundMusicPaused)
            {
                return;
            }
            MajInstances.AudioManager.GetSFX(SETTINGS_BACKGROUND_MUSIC).Play();
            _isSettingsBackgroundMusicPaused = false;
        }
    }
}
