using Cysharp.Threading.Tasks;
using MajdataPlay.Extensions;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.IO;
using MajdataPlay.IO.Storage;
using MajdataPlay.Numerics;
using MajdataPlay.Timer;
using MajdataPlay.Utils;
using MajdataPlay.Drawing;
using MajdataPlay.Scenes.View.Types;
using MajSimai;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using MajdataPlay.Settings;
using UnityEngine;
using UnityEngine.SceneManagement;
using WebSocketSharp;
using MajdataPlay.Diagnostics;
#nullable enable
namespace MajdataPlay.Scenes.View
{
    internal class ViewManager: MajComponent, INoteController
    {
        public static ViewSummary Summary
        {
            get
            {
                return new()
                {
                    State = _state,
                    ErrMsg = _errMsg,
                    Timeline = _thisFrameSec,
                };
            }
        }
        public float AudioLength { get; private set; } = 0f;
        public bool IsStart 
        { 
            get
            {
                switch(_state)
                {
                    case ViewStatus.Playing:
                        return true;
                    default:
                        return false;
                }
            }
        }
        public bool IsAutoplay => AutoplayMode != AutoplayModeOption.Disable;
        public GameModInfo ModInfo { get; private set; }
        public AutoplayModeOption AutoplayMode => MajEnv.SystemSettings.Mod.AutoPlay;
        public JudgeGrade AutoplayGrade { get; private set; } = JudgeGrade.Perfect;
        public Material BreakMaterial { get; private set; }
        public Material DefaultMaterial { get; private set; }
        public Material HoldShineMaterial { get; private set; }
        public float ThisFrameSec => _thisFrameSec;

        /// <summary>Views never judge player input, so no input timestamp is mapped.</summary>
        /// <param name="inputTicks">The input timestamp.</param>
        /// <param name="seconds">Receives zero.</param>
        /// <returns>Always false.</returns>
        public bool TryGetMusicTimeAt(long inputTicks, out float seconds)
        {
            seconds = _thisFrameSec;
            return false;
        }
        public float ThisFixedUpdateSec => _thisFrameSec;
        public float AudioTimeNoOffset => _audioTimeNoOffset;
        public float Offset { get; set; } = 0f;

        public GameObject LoadingIndicator;

        /// <summary>Audio position at the last play or resume, in unscaled source seconds.</summary>
        private double _playbackStartSec;

        /// <summary>Measures wall time only since the last play or resume.</summary>
        private MajTimer _playbackTimer;

        static ViewStatus _state = ViewStatus.Idle;
        static string _errMsg = string.Empty;
        static float _thisFrameSec = 0f;
        static float _audioTimeNoOffset = 0f;

        float _playbackSpeed = 1f;

        /// <summary>Stores the view media cache initialized when the component awakens.</summary>
        private StorageDirectory _cacheDirectory = null!;

        // Assets
        static AudioSampleWrap? _audioSample = null;
        static Sprite? _bgCover = null;
        static string? _videoPath = null;
        //WsServer _httpServer;
        UserSetting _setting = MajEnv.UserSettings;
        NoteLoader _noteLoader;
        NoteManager _noteManager;
        NoteAudioManager _noteAudioManager;
        NotePoolManager _notePoolManager;
        BGManager _bgManager;
        TimeDisplayer _timeDisplayer;
        ChartVisualDisplayer _chartAnalyzer;

        SimaiChart? _chart;

        protected override void Awake()
        {
            base.Awake();
            _cacheDirectory = MajEnv.CacheDirectory.CreateDirectory("View");
            Majdata<ViewManager>.Instance = this;
            Majdata<INoteController>.Instance = this;
            Majdata<INoteTimeProvider>.Instance = this;
            ModInfo = new GameModInfo(MajEnv.SystemSettings.Mod, MajEnv.UserSettings.Game);
            DefaultMaterial = RuntimeDatabase.Note.DefaultMaterial;
            BreakMaterial = RuntimeDatabase.Note.BreakMaterial;
            HoldShineMaterial = RuntimeDatabase.Note.HoldShineMaterial;
            //PlayerSettings.resizableWindow = true;
            //Screen.SetResolution(1920, 1080, false);
        }
        async void Start()
        {
            _bgManager = Majdata<BGManager>.Instance!;
            //_httpServer = Majdata<WsServer>.Instance!;
            _noteLoader = Majdata<NoteLoader>.Instance!;
            _noteManager = Majdata<NoteManager>.Instance!;
            _noteAudioManager = Majdata<NoteAudioManager>.Instance!;
            _notePoolManager = Majdata<NotePoolManager>.Instance!;
            _timeDisplayer = Majdata<TimeDisplayer>.Instance!;
            _chartAnalyzer = Majdata<ChartVisualDisplayer>.Instance!;

            if (!string.IsNullOrEmpty(_videoPath))
            {
                var previousState = _state;
                _state = ViewStatus.Busy;
                try
                {
                    await _bgManager.SetMovieAsync(_videoPath, _bgCover);
                }
                finally
                {
                    if (this != null && _state == ViewStatus.Busy && previousState != ViewStatus.Busy)
                    {
                        _state = previousState;
                    }
                }
            }
            else if (_bgCover is not null)
            {
                _bgManager.DisableVideo();
                _bgManager.SetBackgroundPic(_bgCover);
            }
        }
        void Update()
        {
            switch (_state)
            {
                case ViewStatus.Playing:
                    _thisFrameSec = GetChartTime(_playbackStartSec, _playbackTimer.UnscaledElapsedSeconds, _playbackSpeed, Offset);
                    if (_audioSample != null)
                    {
                        _audioTimeNoOffset = (float)_audioSample.CurrentSec;
                        if (!_audioSample.IsPlaying)
                        {
                            StopAsync().Forget();
                        }
                    }

                    _timeDisplayer.OnPreUpdate();
                    _noteAudioManager.OnPreUpdate();
                    _noteManager.OnPreUpdate();
                    _notePoolManager.OnPreUpdate();
                    
                    _noteManager.OnUpdate();
                    break;
            }
        }
        void LateUpdate()
        {
            switch (_state)
            {
                case ViewStatus.Playing:
                    _noteAudioManager.OnLateUpdate();
                    _noteManager.OnLateUpdate();
                    Majdata<ObjectCounter>.Instance?.OnLateUpdate();
                    break;
            }
        }

        void FixedUpdate()
        {
            switch (_state)
            {
                case ViewStatus.Busy:
                    if(!LoadingIndicator.activeSelf)
                        LoadingIndicator.SetActive(true);
                    break;
                default:
                    if (LoadingIndicator.activeSelf)
                        LoadingIndicator.SetActive(false);
                    break;
            }
        }
        /// <summary>Maps an audio seek position and elapsed wall time to chart seconds.</summary>
        /// <param name="startSec">Source position at play or resume, in seconds.</param>
        /// <param name="elapsedSec">Wall time elapsed since the last play or resume.</param>
        /// <param name="speed">Playback rate applied to elapsed wall time.</param>
        /// <param name="offset">Audio position of chart time zero, in seconds.</param>
        /// <returns>The current chart position in seconds.</returns>
        internal static float GetChartTime(double startSec, double elapsedSec, float speed, float offset)
        {
            return (float)(startSec + elapsedSec * speed - offset);
        }

        /// <summary>Publishes a seek or pause on the same timeline used by the playing frame.</summary>
        /// <param name="positionSec">Current audio position in source seconds.</param>
        private void SetPlaybackPosition(double positionSec)
        {
            _playbackStartSec = positionSec;
            _audioTimeNoOffset = (float)positionSec;
            _thisFrameSec = GetChartTime(positionSec, 0d, _playbackSpeed, Offset);
        }

        internal async UniTask<bool> PlayAsync()
        {
            return await PlayAsync(_playbackSpeed);
        }
        internal async UniTask<bool> PlayAsync(float speed)
        {
            switch(_state)
            {
                case ViewStatus.Ready:
                case ViewStatus.Paused:
                    break;
                default:
                    return false;
            }
            var token = destroyCancellationToken;
            try
            {
                _state = ViewStatus.Busy;
                var viewSpeed = speed > 0f && !float.IsInfinity(speed) ? speed : 1f;
                _playbackSpeed = viewSpeed;
                await UniTask.Yield(token);
                var audio = _audioSample!;
                await _noteAudioManager.GenerateAnswerSFX(_chart!, audio, viewSpeed, 1f / viewSpeed, false, 0);
                await UniTask.SwitchToMainThread(token);
                token.ThrowIfCancellationRequested();
                SetPlaybackPosition(audio.CurrentSec);
                audio.Speed = viewSpeed;
                _noteAudioManager.SeekAnswerTrack(_playbackStartSec, viewSpeed);
                _playbackTimer = MajTimeline.CreateTimer();
                audio.Play();
                _noteAudioManager.PlayAnswerTrack();
                _bgManager.PlayVideo(_audioTimeNoOffset, viewSpeed);
                _state = ViewStatus.Playing;
                return true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                MajDebug.LogException(ex);
                _state = ViewStatus.Error;
                throw;
            }
        }
        internal async UniTask<bool> PauseAsync()
        {
            switch (_state)
            {
                case ViewStatus.Playing:
                    break;
                default:
                    return false;
            }
            var token = destroyCancellationToken;
            try
            {
                _state = ViewStatus.Busy;
                await UniTask.Yield(token);
                _audioSample!.Pause();
                _noteAudioManager.PauseAnswerTrack();
                _bgManager.PauseVideo();
                SetPlaybackPosition(_audioSample.CurrentSec);
                _state = ViewStatus.Paused;
                return true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                MajDebug.LogException(ex);
                _state = ViewStatus.Error;
                throw;
            }
        }
        internal async UniTask<bool> StopAsync()
        {
            switch (_state)
            {
                case ViewStatus.Playing:
                case ViewStatus.Paused:
                    break;
                default:
                    return false;
            }
            var token = destroyCancellationToken;
            try
            {
                _state = ViewStatus.Busy;
                await UniTask.Yield(token);
                _audioSample!.Stop();
                _noteAudioManager.StopAnswerTrack();
                _thisFrameSec = 0;
                _audioTimeNoOffset = 0;
                ClearAll();
                _bgManager.StopVideo();
                _bgManager.SetBackgroundPic(null);
                _state = ViewStatus.Loaded;
                return true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                MajDebug.LogException(ex);
                _state = ViewStatus.Error;
                throw;
            }
        }
        void ClearAll()
        {
            _noteLoader.Clear();
            _noteManager.Clear();
            _notePoolManager.Clear();
            _noteAudioManager.Clear();
            Majdata<NoteEffectPool>.Instance?.Reset();
            Majdata<ObjectCounter>.Instance?.Clear();
            Majdata<MultTouchHandler>.Instance?.Clear();
        }
        internal async UniTask<bool> ResetAsync()
        {
            switch(_state)
            {
                case ViewStatus.Idle:
                    return false;
            }
            try
            {
                while(_state is ViewStatus.Busy)
                    await UniTask.Yield();
                _state = ViewStatus.Busy;
                await UniTask.Yield();
                _thisFrameSec = 0;
                _audioTimeNoOffset = 0;
                if (_audioSample is not null)
                    _audioSample.Dispose();
                await SceneManager.LoadSceneAsync("View");
                return true;
            }
            finally
            {
                _state = ViewStatus.Idle;
            }
        }
        internal async Task LoadAssests(string audioPath, string bgPath, string? pvPath)
        {
            while (_state is ViewStatus.Busy)
                await UniTask.Yield();
            _state = ViewStatus.Busy;
            try
            {
                if(_audioSample is not null) _audioSample.Dispose();
                var sample = await MajInstances.AudioManager.LoadMusicAsync(audioPath, true, true);
                if (FileSystem.File.Open(bgPath).Exists)
                {
                    var cover = await SpriteLoader.LoadFromFileAsync(bgPath);
                    _bgCover = cover;
                }
                else
                {
                    _bgCover = null;
                }
                _videoPath = pvPath;
                _audioSample = sample;
                _state = ViewStatus.Loaded;
            }
            catch (Exception ex)
            {
                MajDebug.LogException(ex);
                _errMsg = ex.ToString();
                _state = ViewStatus.Error;
                throw;
            }
        }
        /*internal async Task LoadAssests(byte[] audio, byte[] bg, byte[]? pv)
        {
            while (_state is ViewStatus.Busy)
                await UniTask.Yield();
            _state = ViewStatus.Busy;
            try
            {
                var sampleCachePath = Path.Combine(_cacheDirectory.Location, "track.majplay");
                var videoCachePath = Path.Combine(_cacheDirectory.Location, "video.majplay");
                await File.WriteAllBytesAsync(sampleCachePath, audio);

                var sample = await MajInstances.AudioManager.LoadMusicAsync(sampleCachePath, true);
                if (pv is null || pv.Length == 0)
                {
                    var cover = await SpriteLoader.LoadAsync(bg);
                    _bgCover = cover;
                    _videoPath = string.Empty;
                }
                else
                {
                    await File.WriteAllBytesAsync(videoCachePath, pv);
                    _videoPath = videoCachePath;
                }
                _audioSample = sample;

                _state = ViewStatus.Loaded;
            }
            catch (Exception ex)
            {
                MajDebug.LogException(ex);
                _errMsg = ex.ToString();
                _state = ViewStatus.Error;
                throw;
            }
        }*/
        /// <summary>Prepares a preview chart at a source audio position on the main thread.</summary>
        /// <param name="startAt">Requested seek position in audio seconds.</param>
        /// <param name="fumen">Simai chart text.</param>
        /// <param name="offset">Audio position of chart time zero, in seconds.</param>
        /// <returns>A task completing when the chart is ready to play.</returns>
        /// <exception cref="InvalidOperationException">No preview audio has been loaded.</exception>
        internal async Task ParseAndLoadChartAsync(double startAt, string fumen, float offset)
        {
            var token = destroyCancellationToken;
            while (_state is ViewStatus.Busy)
            {
                await UniTask.Yield(token);
            }
            _state = ViewStatus.Busy;
            try
            {
                var audio = _audioSample ?? throw new InvalidOperationException("Load preview audio before playing a chart.");
                var chart = await SimaiParser.ParseChartAsync(string.Empty, string.Empty, fumen);
                await UniTask.SwitchToMainThread(token);
                token.ThrowIfCancellationRequested();
                Offset = offset;
                AudioLength = (float)audio.Length.TotalSeconds;
                _chartAnalyzer.SetSimaiChart(chart, offset: Offset, length: AudioLength);
                var range = new Range<double>(startAt - Offset, double.MaxValue);
                _chart = chart.Clamp(range);

                var tapSpeed = Math.Abs(_setting.Game.TapSpeed);

                if (_setting.Game.TapSpeed < 0)
                    _noteLoader.NoteSpeed = -((float)(107.25 / (71.4184491 * Mathf.Pow(tapSpeed + 0.9975f, -0.985558604f))));
                else
                    _noteLoader.NoteSpeed = ((float)(107.25 / (71.4184491 * Mathf.Pow(tapSpeed + 0.9975f, -0.985558604f))));
                _noteLoader.TouchSpeed = _setting.Game.TouchSpeed;
                _noteLoader.SlidePathStyle = _setting.Display.SlidePathStyle;

                await _noteLoader.LoadNotesIntoPoolAsync(_chart, token);
                await _noteManager.InitAsync();
                await UniTask.SwitchToMainThread(token);
                if (_videoPath.IsNullOrEmpty())
                {
                    _bgManager.DisableVideo();
                    _bgManager.SetBackgroundPic(_bgCover);
                }
                else
                {
                    await _bgManager.SetMovieAsync(_videoPath, _bgCover);
                }
                await UniTask.SwitchToMainThread(token);
                token.ThrowIfCancellationRequested();
                audio.CurrentSec = startAt;
                SetPlaybackPosition(audio.CurrentSec);
                _state = ViewStatus.Ready;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                MajDebug.LogException(ex);
                _errMsg = ex.ToString();
                _state = ViewStatus.Error;
                throw;
            }
        }
        void OnDestroy()
        {
            Majdata<ViewManager>.Free();
            Majdata<INoteController>.Free();
            Majdata<INoteTimeProvider>.Free();
        }
    }
}
