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
#if GODOT
using MajdataPlay.GodotPlayer;
#else
using UnityEngine;
using UnityEngine.SceneManagement;
using WebSocketSharp;
#endif
using MajdataPlay.Diagnostics;
#nullable enable
namespace MajdataPlay.Scenes.View
{
#if GODOT
    /// <summary>Hosts the original preview transport for a converted View scene.</summary>
    internal sealed class ViewManager : IDisposable
    {
        /// <summary>Scene providing launch media, note controls and the converted video surface.</summary>
        private readonly ViewScene _scene;

        /// <summary>Gets the editor channel retained across visits to Settings.</summary>
        private AudioSampleWrap? _audioSample => _scene.Host.Track;

        /// <summary>Gets the editor cover retained across visits to Settings.</summary>
        private Godot.Texture2D? _bgCover => _scene.Host.Cover;

        /// <summary>Gets the editor movie path retained across visits to Settings.</summary>
        private string? _videoPath => _scene.Host.Movie;

        /// <summary>Gets the background of the converted scene.</summary>
        private BGManager _bgManager => _scene.Background;

        /// <summary>Gets the note and answer channels of the current preview.</summary>
        private NoteAudioManager _noteAudioManager => _scene.Sounds;

        /// <summary>Attaches the editor protocol to the current scene.</summary>
        /// <param name="scene">The preview canvas and its media host.</param>
        internal ViewManager(ViewScene scene)
        {
            _scene = scene;
            _state = _audioSample == null ? ViewStatus.Idle : ViewStatus.Loaded;
            _thisFrameSec = 0;
            _errMsg = string.Empty;
            Majdata<ViewManager>.Instance = this;
        }

        /// <summary>Releases the live controls while retaining previously loaded media.</summary>
        public void Dispose()
        {
            if (ReferenceEquals(Majdata<ViewManager>.Instance, this))
            {
                Majdata<ViewManager>.Free();
                _thisFrameSec = 0;
                _state = _audioSample == null ? ViewStatus.Idle : ViewStatus.Loaded;
            }
        }
#else
    internal class ViewManager: MajComponent, INoteController
    {
#endif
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
#if !GODOT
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
#endif
        public float Offset { get; set; } = 0f;

#if !GODOT
        public GameObject LoadingIndicator;

#endif
        float _timerStartAt = 0f;

        static ViewStatus _state = ViewStatus.Idle;
        static string _errMsg = string.Empty;
        static float _thisFrameSec = 0f;
        static float _audioTimeNoOffset = 0f;

        float _playbackSpeed = 1f;

#if !GODOT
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

#endif
        SimaiChart? _chart;
        

        static MajTimer _timer = MajTimeline.CreateTimer();
        
#if !GODOT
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
#endif
#if GODOT
        /// <summary>Restores the background when the scene opens with media loaded.</summary>
        /// <returns>The preparation of the first video frame.</returns>
        internal async Task Start()
        {
#else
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

#endif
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
#if GODOT
        /// <summary>Advances the editor timeline on the host scene's render frame.</summary>
        internal void Update()
#else
        void Update()
#endif
        {
            switch (_state)
            {
                case ViewStatus.Playing:
                    
                    var elasped = _timer.UnscaledElapsedSecondsAsFloat;
                    _thisFrameSec = (elasped - _timerStartAt - Offset / _playbackSpeed) * _playbackSpeed;
                    if (_audioSample != null)
                    {
                        _audioTimeNoOffset = (float)_audioSample.CurrentSec * _playbackSpeed;
                        if (!_audioSample.IsPlaying)
                        {
                            StopAsync().Forget();
                        }
                    }

#if GODOT
                    if (_state == ViewStatus.Playing)
                    {
                        _scene.Display(_thisFrameSec, AudioLength);
                    }
#else
                    _timeDisplayer.OnPreUpdate();
                    _noteAudioManager.OnPreUpdate();
                    _noteManager.OnPreUpdate();
                    _notePoolManager.OnPreUpdate();
                    
                    _noteManager.OnUpdate();
#endif
                    break;
            }
        }
#if !GODOT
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
#endif
        /// <summary>Yields to the active scene loop before updating a preview channel.</summary>
        /// <returns>The next editor frame in the owning engine.</returns>
#if GODOT
        private Task YieldFrameAsync()
        {
            return PlayerSession.Instance.NextFrameAsync(_scene.Lifetime);
        }
#else
        private static YieldAwaitable YieldFrameAsync()
        {
            return UniTask.Yield();
        }
#endif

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
            try
            {
                while (_state is ViewStatus.Busy)
                {
                    await YieldFrameAsync();
                }
                _state = ViewStatus.Busy;
                var viewSpeed = speed > 0f ? speed : 1f;
                _playbackSpeed = viewSpeed;
#if !GODOT
                await UniTask.SwitchToMainThread();
#endif
                await YieldFrameAsync();
                await _noteAudioManager.GenerateAnswerSFX(_chart!, _audioSample!, viewSpeed, 1f / viewSpeed, false, 0);
#if GODOT
                _scene.Lifetime.ThrowIfCancellationRequested();
#endif
                _timerStartAt = _timer.UnscaledElapsedSecondsAsFloat - (float)_audioSample!.CurrentSec;
                _state = ViewStatus.Playing;
                _audioTimeNoOffset = (float)_audioSample!.CurrentSec;
                _audioSample!.Speed = viewSpeed;
                _noteAudioManager.SeekAnswerTrack(_audioSample.CurrentSec, viewSpeed);
                _audioSample.Play();
                _noteAudioManager.PlayAnswerTrack();
                _bgManager.PlayVideo(_audioTimeNoOffset, viewSpeed);
#if !GODOT
                await UniTask.SwitchToThreadPool();
#endif
                return true;
            }
#if GODOT
            catch (OperationCanceledException) when (_scene.Lifetime.IsCancellationRequested)
            {
                throw;
            }
#endif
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
            try
            {
                while (_state is ViewStatus.Busy)
                {
                    await YieldFrameAsync();
                }
                _state = ViewStatus.Busy;
                await YieldFrameAsync();
                _audioSample!.Pause();
                _noteAudioManager.PauseAnswerTrack();
                _bgManager.PauseVideo();
                _thisFrameSec = (float)_audioSample.CurrentSec;
                _state = ViewStatus.Paused;
                return true;
            }
#if GODOT
            catch (OperationCanceledException) when (_scene.Lifetime.IsCancellationRequested)
            {
                throw;
            }
#endif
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
            try
            {
                while (_state is ViewStatus.Busy)
                {
                    await YieldFrameAsync();
                }
                _state = ViewStatus.Busy;
                await YieldFrameAsync();
                _audioSample!.Stop();
                _noteAudioManager.StopAnswerTrack();
                _thisFrameSec = 0;
#if GODOT
                _scene.ClearPlayback();
#else
                ClearAll();
#endif
                _bgManager.StopVideo();
                _bgManager.SetBackgroundPic(null);
                _state = ViewStatus.Loaded;
                return true;
            }
#if GODOT
            catch (OperationCanceledException) when (_scene.Lifetime.IsCancellationRequested)
            {
                throw;
            }
#endif
            catch (Exception ex)
            {
                MajDebug.LogException(ex);
                _state = ViewStatus.Error;
                throw;
            }
        }
#if !GODOT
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
#endif
        internal async Task LoadAssests(string audioPath, string bgPath, string? pvPath)
        {
            while (_state is ViewStatus.Busy)
            {
                await YieldFrameAsync();
            }
            _state = ViewStatus.Busy;
            try
            {
#if GODOT
                _scene.ClearPlayback();
#else
                if(_audioSample is not null) _audioSample.Dispose();
#endif
                var sample = await MajInstances.AudioManager.LoadMusicAsync(audioPath, true, true);
#if GODOT
                // The BASS backends finish loading on a worker thread.
                await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread);
                _scene.BindMedia(sample, bgPath, pvPath);
#else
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
#endif
                _state = ViewStatus.Loaded;
            }
#if GODOT
            catch (OperationCanceledException) when (_scene.Lifetime.IsCancellationRequested)
            {
                throw;
            }
#endif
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
        internal async Task ParseAndLoadChartAsync(double startAt, string fumen)
        {
            while (_state is ViewStatus.Busy)
            {
                await YieldFrameAsync();
            }
            _state = ViewStatus.Busy;
            try
            {
#if GODOT
                _scene.ClearPlayback();
                if (_audioSample == null)
                {
                    throw new InvalidOperationException("Load a local track before starting playback.");
                }
#endif
                _chart = await SimaiParser.ParseChartAsync(string.Empty, string.Empty, fumen);
#if GODOT
                _scene.Lifetime.ThrowIfCancellationRequested();
#endif
                AudioLength = (float)_audioSample!.Length.TotalSeconds;
#if GODOT
                _scene.DisplayChart(_chart, AudioLength);
#else
                _chartAnalyzer.SetSimaiChart(_chart, (float)_audioSample.Length.TotalSeconds);
                await UniTask.SwitchToMainThread();
#endif
                var range = new Range<double>(startAt-Offset, double.MaxValue);
                _chart = _chart.Clamp(range);
#if GODOT
                await _scene.LoadNotesAsync(_chart);
                _scene.Lifetime.ThrowIfCancellationRequested();
#else
                await UniTask.SwitchToMainThread();

                var tapSpeed = Math.Abs(_setting.Game.TapSpeed);

                if (_setting.Game.TapSpeed < 0)
                    _noteLoader.NoteSpeed = -((float)(107.25 / (71.4184491 * Mathf.Pow(tapSpeed + 0.9975f, -0.985558604f))));
                else
                    _noteLoader.NoteSpeed = ((float)(107.25 / (71.4184491 * Mathf.Pow(tapSpeed + 0.9975f, -0.985558604f))));
                _noteLoader.TouchSpeed = _setting.Game.TouchSpeed;
                _noteLoader.SlidePathStyle = _setting.Display.SlidePathStyle;

                await _noteLoader.LoadNotesIntoPoolAsync(_chart);
                await _noteManager.InitAsync();
                await UniTask.SwitchToMainThread();
#endif
                if (string.IsNullOrEmpty(_videoPath))
                {
                    _bgManager.DisableVideo();
                    _bgManager.SetBackgroundPic(_bgCover);
                }
                else
                {
                    await _bgManager.SetMovieAsync(_videoPath, _bgCover);
                }
#if GODOT
                _scene.Lifetime.ThrowIfCancellationRequested();
#endif
                _audioSample!.CurrentSec = startAt;
#if !GODOT
                await UniTask.SwitchToThreadPool();
#endif
                _state = ViewStatus.Ready;
            }
#if GODOT
            catch (OperationCanceledException) when (_scene.Lifetime.IsCancellationRequested)
            {
                throw;
            }
#endif
            catch (Exception ex)
            {
                MajDebug.LogException(ex);
                _errMsg = ex.ToString();
                _state = ViewStatus.Error;
                throw;
            }
        }
#if !GODOT
        void OnDestroy()
        {
            Majdata<ViewManager>.Free();
            Majdata<INoteController>.Free();
            Majdata<INoteTimeProvider>.Free();
        }
#endif
    }
}
