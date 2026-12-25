#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
using System.Threading;
#else
using MajdataPlay.Utils;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
#endif
using MajdataPlay.IO;
using Cysharp.Threading.Tasks;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Settings;
#if !GODOT
using UnityEngine.Serialization;
#endif
using System;

#nullable enable
namespace MajdataPlay.Scenes.TotalResult
{
#if GODOT
    /// <summary>Drives the source course result controls and exit binding on Godot.</summary>
    internal sealed class TotalResultManager : IUiInputRoot, IDisposable
#else
    public class TotalResultManager : MonoBehaviour, IUiInputRoot
#endif
    {
        /// <inheritdoc/>
        MajScenes IUiInputRoot.InputScene => MajScenes.TotalResult;

        /// <summary>Gets whether the exit action completed for the processed input frame.</summary>
        private readonly UiActionBinding _exitInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A4);

#if GODOT
        /// <summary>Original life bar group.</summary>
        private readonly Control _hpDisplayer;

        /// <summary>Converted Slider fill rectangle.</summary>
        private readonly SceneGauge _hpSlider;

        /// <summary>Life, total achievement and course name controls.</summary>
        private readonly SceneText _hpTextDisplayer, _totalAchievementDisplayer, _titleDisplayer;

        /// <summary>Current course including results and any unfinished stages.</summary>
        private readonly GameInfo _gameInfo;

        /// <summary>Stops pending stage cover requests on departure.</summary>
        private readonly CancellationTokenSource _lifetime = new();

        /// <summary>Original total-results input delay, owned by the scene.</summary>
        private readonly Tween _delay;
#else
        [SerializeField]
        [FormerlySerializedAs("hpDisplayer")]
        GameObject _hpDisplayer;

        [SerializeField]
        [FormerlySerializedAs("hpSlider")]
        Slider _hpSlider;

        [SerializeField]
        [FormerlySerializedAs("hpTextDisplayer")]
        TextMeshProUGUI _hpTextDisplayer;

        [SerializeField]
        [FormerlySerializedAs("totalAchievementDisplayer")]
        TextMeshProUGUI _totalAchievementDisplayer;

        [SerializeField]
        [FormerlySerializedAs("titleDisplayer")]
        TextMeshProUGUI _titleDisplayer;

        [SerializeField]
        [FormerlySerializedAs("songCoverDisplayerListRoot")]
        GameObject _songCoverDisplayerListRoot;

#endif
        DanSongCoverDisplayer[] _songCoverDisplayers = Array.Empty<DanSongCoverDisplayer>();

#if !GODOT
        GameInfo _gameInfo = Majdata<GameInfo>.Instance!;
#endif
        bool _isExited = false;
        bool _isInited = false;
#if GODOT
        /// <summary>Binds the course to the existing rows without changing their order or capacity.</summary>
        /// <param name="scene">Converted total-results scene root.</param>
        /// <param name="gameInfo">The course whose final state is displayed.</param>
        internal TotalResultManager(TotalResultScene scene, GameInfo gameInfo)
        {
            _gameInfo = gameInfo;
            var main = scene.GetNode<Control>("CanvasTemplate/Main_Display");
            _hpDisplayer = main.GetNode<Control>("HPDisplayer");
            _hpSlider = new SceneGauge(_hpDisplayer.GetNode<Control>("HP/Slidebar"));
            _hpTextDisplayer = new SceneText(_hpDisplayer.GetNode<Label>("Text"));
            _totalAchievementDisplayer = new SceneText(main.GetNode<Label>("AchievementDisplayer/Achievement"));
            _titleDisplayer = new SceneText(main.GetNode<Label>("Title"));
            main.GetNode<Control>("Indicators/Mod").Visible = MajEnv.SystemSettings.Mod.IsAnyModActive();
            var rows = main.GetNode<Control>("SongDisplayers");
            var colors = scene.GetMeta("difficulty_colors").AsColorArray();
            _songCoverDisplayers = new DanSongCoverDisplayer[rows.GetChildCount()];
            for (var i = 0; i < _songCoverDisplayers.Length; i++)
            {
                var row = rows.GetChild<Control>(i);
                _songCoverDisplayers[i] = new DanSongCoverDisplayer(row, colors);
                row.Hide();
            }
            _delay = scene.CreateTween();
            UiInputRouter.Register(this, scene);
            var confirm = main.GetNode<Control>("Buttons/Button4");
            SceneControls.Observe(confirm, _exitInput);
            SceneControls.Bind(confirm, Exit);
            Start();
        }

        /// <summary>Releases pending image requests and the input route before leaving the scene.</summary>
        public void Dispose()
        {
            _delay.TryCancel();
            _lifetime.Cancel();
            _lifetime.Dispose();
            UiInputRouter.Unregister(this);
        }

        /// <summary>Populates the original course summary and schedules its controls.</summary>
        private void Start()
#else
        void Awake()
        {
            Majdata<TotalResultManager>.Instance = this;
            InputManager.TouchButtonRingEdge = 4.8f;
            CabinetLed.SetAllLight(Color.white);

            var songCoverDisplayerListRoot = _songCoverDisplayerListRoot.transform;
            var displayerCount = songCoverDisplayerListRoot.childCount;
            _songCoverDisplayers = new DanSongCoverDisplayer[displayerCount];

            for (var i = 0; i < displayerCount; i++)
            {
                var gameObject = songCoverDisplayerListRoot.GetChild(i).gameObject;
                _songCoverDisplayers[i] = gameObject.GetComponent<DanSongCoverDisplayer>();
                gameObject.SetActive(false);
            }
        }
        void Start()
#endif
        {
            var danInfo = _gameInfo.DanInfo!;
            var results = _gameInfo.Results;
            var levels = _gameInfo.Levels;
            var songInfos = _gameInfo.Charts;
            var name = danInfo.Name;
#if GODOT
            var isClassic = MajEnv.UserSettings.Judge.Mode == JudgeModeOption.Classic;
#else
            var isClassic = MajInstances.GameManager.UserSettings.Judge.Mode == JudgeModeOption.Classic;
#endif
            var totalAchievementValue = _gameInfo.TotalAchievement(isClassic);
            if (_gameInfo.IsDanLifeEnabled)
            {
#if GODOT
                _hpTextDisplayer.SetFormatted($"{_gameInfo.CurrentHP}/<size=75%>{_gameInfo.MaxHP}");
#else
                _hpTextDisplayer.text = $"{_gameInfo.CurrentHP}/<size=75%>{_gameInfo.MaxHP}";
#endif
                _hpSlider.value = _gameInfo.CurrentHP / (float)_gameInfo.MaxHP;
            }
            else
            {
                _hpTextDisplayer.text = "  --";
                _hpSlider.value = 0;
                _hpDisplayer.SetActive(false);
            }
            _totalAchievementDisplayer.text = isClassic ? $"{totalAchievementValue:F2}%" : $"{totalAchievementValue:F4}%";
#if GODOT
            _titleDisplayer.Fit(name);
            GD.Print($"[TotalResult] {results.Length} stages, total {totalAchievementValue:F4}%, HP {_gameInfo.CurrentHP}/{_gameInfo.MaxHP}");
#else
            _titleDisplayer.text = name;

#endif
            for (var i = 0; i < results.Length; i++)
            {
                if(i >= _songCoverDisplayers.Length)
                {
                    break;
                }
                var result = default(GameResult?);
                var songDetail = songInfos[i];
                var displayer = _songCoverDisplayers[i];
                if (results[i].SongDetail is null)
                {
                    result = null;
                }
                else
                {
                    result = results[i];
                }
                displayer.SetSongDetail(songDetail,
                    (ChartLevel)danInfo.SongLevels[i],
                    result,
#if GODOT
                    _lifetime.Token);
#else
                    gameObject.GetCancellationTokenOnDestroy());
#endif
                displayer.gameObject.SetActive(true);
            }

#if GODOT
            _delay.TweenInterval(InputDelayMilliseconds / 1000d);
            _delay.TweenCallback(Callable.From(EnableConfirmation));
#else
            DelayBind().Forget();
#endif
            MajInstances.AudioManager.StopSFX("bgm_result.mp3");
            MajInstances.AudioManager.PlaySFX("bgm_dan.mp3", true);
#if !GODOT
            if (!_gameInfo.IsDanLifeEnabled || _gameInfo.CurrentHP > 0)
            {
                MajInstances.AudioManager.PlaySFX("challenge_clear.wav");
            }
            else
            {
                MajInstances.AudioManager.PlaySFX("challenge_fail.wav");
            }
#endif

        }

        /// <summary>Time before the player can dismiss total results.</summary>
        private const int InputDelayMilliseconds = 1000;

#if GODOT
        /// <summary>Enables the original exit action and cabinet cue after the delay.</summary>
        private void EnableConfirmation()
        {
#if GODOT_PC
            PlayerSession.Instance.Lights.ConfirmCourse();
#endif
            _isInited = true;
        }
#else
        async UniTaskVoid DelayBind()
        {
            await UniTask.Delay(InputDelayMilliseconds);
            CabinetLed.SetButtonLight(Color.green, 3);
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

#endif
        /// <inheritdoc/>
        void IUiInputHandler.CancelInput()
        {
            _exitInput.Cancel();
        }

        /// <summary>Handles the frame's exit action after the input has been sampled.</summary>
        /// <param name="context">The active input dispatch.</param>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            var frame = context.Frame;
            if (_isExited || !_isInited || !frame.IsValid)
            {
                return;
            }
            if (context.TryConsume(_exitInput, UiTrigger.ClickCompleted))
            {
                Exit();
            }
        }

        /// <summary>Stops the original background track and returns once to the selected course.</summary>
        private void Exit()
        {
            if (!_isInited || _isExited)
            {
                return;
            }
            MajInstances.AudioManager.StopSFX("bgm_dan.mp3");
            _isExited = true;
#if GODOT
            PlayerSession.Instance.Switch(MajScenes.List, false);
#else
            MajInstances.SceneSwitcher.SwitchScene("List", false);
#endif
        }

#if !GODOT
        void OnDestroy()
        {
            if (ReferenceEquals(Majdata<TotalResultManager>.Instance, this))
            {
                Majdata<TotalResultManager>.Free();
            }
            InputManager.TouchButtonRingEdge = 5.4f;
        }
#endif
    }
}
