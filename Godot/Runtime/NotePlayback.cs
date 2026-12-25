#nullable enable
using Godot;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Parsing;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Settings;
using MajdataPlay.Utils;
using MajSimai;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Bridges a prepared Simai chart to the same cabinet, note and audio controllers in Game and View.</summary>
    internal sealed class NotePlayback : INoteController, IDisposable
    {
        /// <summary>Gets the original controller for ordered clicks, holds and simulated contacts.</summary>
        internal NoteManager Input { get; }

        /// <summary>Gets the original score and result counter for this round.</summary>
        internal ObjectCounter Counter { get; private set; } = null!;

        /// <summary>Gets the original per-frame note sound dispatcher.</summary>
        internal NoteAudioManager Sounds { get; private set; } = null!;

        /// <summary>Gets the frame sample paired with the current input clock.</summary>
        float INoteTimeProvider.ThisFrameSec => Seconds;

        /// <inheritdoc/>
        public float AudioLength { get; private set; }

        /// <inheritdoc/>
        public bool IsStart { get; private set; }

        /// <inheritdoc/>
        bool INoteController.IsAutoplay => Mods.AutoPlay != AutoplayModeOption.Disable;

        /// <inheritdoc/>
        JudgeGrade INoteController.AutoplayGrade => JudgeGrade.Perfect;

        /// <inheritdoc/>
        GameModInfo INoteController.ModInfo => Mods;

        /// <summary>Maps a source click to chart time using the shared input timestamp mapper.</summary>
        /// <param name="inputTicks">Timestamp from the original input system.</param>
        /// <param name="seconds">Mapped chart time when available.</param>
        /// <returns>Whether the current sample could represent the click.</returns>
        bool INoteTimeProvider.TryGetMusicTimeAt(long inputTicks, out float seconds)
        {
            return _clock.TryMap(inputTicks, MajTimeline.FrameCount, out seconds);
        }

        /// <summary>Gets the current monotonic audio time in seconds.</summary>
        internal float Seconds { get; private set; }

        /// <summary>Gets the game and course modifiers selected for the active round.</summary>
        internal GameModInfo Mods { get; private set; }

        /// <summary>Native slide templates resolved from the current scene by loader slot.</summary>
        private readonly Dictionary<int, NativeSlidePrefab> _nativeSlides = new();

        /// <summary>Wi-Fi prefab points read from the converted playfield on its owning thread.</summary>
        private readonly Vector2[] _wifiPositions;

        /// <summary>Signed scale and canvas rotation from each Wi-Fi sprite transform.</summary>
        private readonly Vector3[] _wifiTransforms;

        /// <summary>Gets the original local position and angle of Just_wifi in its prefab.</summary>
        internal Vector3 WifiResult { get; }

        /// <summary>Notes currently activated by the original pools, in chart order.</summary>
        private readonly List<PlayableNote> _notes = new();

        /// <summary>Owns the rented slide buffers, including paths not yet active on scene exit.</summary>
        private readonly List<PlayableNote> _paths = new();

        /// <summary>Each-line views currently bound to the active heads.</summary>
        private readonly List<EachLineDrop> _guides = new();

        /// <summary>Next distinct touch binding for this chart.</summary>
        private int _nextSlot;

        /// <summary>Gets the shared queues and pool capacities for the non-slide views.</summary>
        internal NotePoolManager Pools { get; }

        /// <summary>Sensor queues instantiated when the chart is attached to its selected skin.</summary>
        private MultTouchHandler? _touchHandler;

        /// <summary>Gets the active contact queues for the 33 touch border positions.</summary>
        internal MultTouchHandler TouchHandler => _touchHandler ??= new MultTouchHandler();

        /// <summary>Original per-chart ring and touch hold displayers.</summary>
        private readonly NoteEffectPool _effects = new();

        /// <summary>Gets the source queue for independent slide activation.</summary>
        internal SlideUpdater Slides => Input._slideUpdater;

        /// <summary>Gets the active judgment mode used by the source slide loader.</summary>
        internal bool IsClassicMode => MajEnv.UserSettings.Judge.Mode == JudgeModeOption.Classic;

        /// <summary>Maps press timestamps to the local chart clock.</summary>
        private MusicTimeMap _clock;

        /// <summary>Gets or sets the earliest appearance computed by the original loader.</summary>
        internal float FirstNoteAppearTiming { get; set; }

        /// <summary>Loader of the current chart, which publishes its progress.</summary>
        private NoteLoader? _loader;

        /// <summary>Gets the fraction of the chart's notes loaded so far.</summary>
        internal double LoadProgress => _loader?.Progress ?? 0;

        /// <summary>The converted note renderer.</summary>
        private readonly Playfield _field;

        /// <summary>Node owning the source note sound channels.</summary>
        private readonly AudioStreamPlayer _player;

        /// <summary>Creates a note session for gameplay or the chart editor.</summary>
        /// <param name="field">Renderer in the original scene.</param>
        /// <param name="player">Source music and effects node.</param>
        /// <param name="mods">Active gameplay modifiers.</param>
        /// <param name="round">Current queue, or null for a chart editor preview.</param>
        internal NotePlayback(Playfield field, AudioStreamPlayer player, GameModInfo mods, GameInfo? round)
        {
            _field = field;
            _player = player;
            Mods = mods;
            Counter = new ObjectCounter(round);
            Input = new NoteManager(this, mods);
            Pools = new NotePoolManager(this);
            if (field.HasMeta("wifi_result"))
            {
                WifiResult = field.GetMeta("wifi_result").AsVector3();
            }
            if (field.HasMeta("wifi_positions"))
            {
                using var positions = field.GetMeta("wifi_positions");
                using var transforms = field.GetMeta("wifi_transforms");
                _wifiPositions = positions.AsVector2Array();
                _wifiTransforms = transforms.AsVector3Array();
            }
            else
            {
                _wifiPositions = Array.Empty<Vector2>();
                _wifiTransforms = Array.Empty<Vector3>();
            }
        }

        /// <summary>Loads note metadata, touch groups and the frame-driven source answer schedule.</summary>
        /// <param name="chart">The prepared chart in gameplay clock units.</param>
        /// <param name="clockCount">Source count-in length, or zero for editor and practice playback.</param>
        /// <param name="token">Scene or editor command lifetime.</param>
        /// <returns>Completion of every chart loader.</returns>
        /// <exception cref="OperationCanceledException">The scene was closed or the command superseded.</exception>
        /// <param name="music">The existing BASS track for sample-accurate answers, or null for the engine mixer.</param>
        /// <param name="slidePathStyle">Arrow placement of connection slides, or null for the user setting.</param>
        /// <param name="isSimaiSlideTranslated">Whether simai slides are built as extend slides, as the game does.</param>
        internal async Task LoadAsync(SimaiChart chart, int clockCount, CancellationToken token, AudioSampleWrap? music = null,
            SlidePathStyle? slidePathStyle = null, bool isSimaiSlideTranslated = true)
        {
            token.ThrowIfCancellationRequested();
            var loader = new NoteLoader(this)
            {
                NoteSpeed = GameplayChart.GetNoteSpeed(MajEnv.UserSettings.Game.TapSpeed),
                IsSimaiSlideTranslated = isSimaiSlideTranslated,
                SlidePathStyle = slidePathStyle ?? MajEnv.UserSettings.Display.SlidePathStyle,
                TouchSpeed = MajEnv.UserSettings.Game.TouchSpeed
            };
            _loader = loader;
            if (MajEnv.Mode != RunningMode.View)
            {
                var chartRotation = Math.Clamp(MajEnv.UserSettings.Game.Rotation, -7, 7);
                loader.ChartRotation = chartRotation + 2 * (int)MajEnv.SystemSettings.Rendering.GameplayScreenRotationAngle;
            }
            await loader.LoadNotesIntoPoolAsync(chart, token);
            token.ThrowIfCancellationRequested();
            var sounds = AudioManager.UsesGodotMixer
                ? new NoteAudioManager(name => new GodotAudioSample(_player, name))
                : new NoteAudioManager(MajInstances.AudioManager.GetSFX);
            try
            {
                // ViewManager receives playback speed with Play and schedules its own answers on Play and Resume.
                if (MajEnv.Mode != RunningMode.View)
                {
                    await sounds.GenerateAnswerSchedule(chart, music, Mods.PlaybackSpeed, 1f, clockCount == 0, clockCount);
                }
                token.ThrowIfCancellationRequested();
                Sounds = sounds;
            }
            catch
            {
                sounds.Dispose();
                throw;
            }
            _effects.Init(loader);
            _field.Bind(_notes, _guides, Mods, _effects, TouchHandler);
            _field.Show();
        }

        /// <summary>Reserves a stable identity for a reusable touch or button binding.</summary>
        /// <returns>A chart-local identifier used by the original hold groups.</returns>
        internal int AllocateSlot()
        {
            return _nextSlot++;
        }

        /// <summary>Creates a source note and its reusable presentation in the same pool slot.</summary>
        /// <typeparam name="T">Ring or touch behaviour requested by the note manager.</typeparam>
        /// <returns>The controller registered with the source updater.</returns>
        internal T CreateHead<T>() where T : NoteDrop, new()
        {
            var head = new T();
            head.Attach(this, new PlayableNote(this, head));
            return head;
        }

        /// <summary>Detaches the visual before the source pool can reuse this controller in the same frame.</summary>
        /// <param name="view">Completed note associated with the active chart.</param>
        /// <param name="behaviour">Controller returned to the original typed pool, except for single-use slides.</param>
        internal void Retire(PlayableNote view, NoteDrop behaviour)
        {
            if (!_notes.Remove(view))
            {
                return;
            }
            if (view.Grade.HasValue && !Counter.IsGameOver)
            {
                _field.Effects?.Show(view);
            }
            if (behaviour is not SlideBase)
            {
                Pools.Collect(behaviour);
            }
        }

        /// <summary>Resolves the requested native path without reading unrelated prefab data.</summary>
        /// <param name="index">Original loader array index.</param>
        /// <returns>The shared poses for this shape.</returns>
        /// <exception cref="InvalidOperationException">The converted scene omits the requested prefab.</exception>
        internal NativeSlidePrefab GetPrefab(int index)
        {
            if (!_nativeSlides.TryGetValue(index, out var prefab))
            {
                prefab = new NativeSlidePrefab(_field, index);
                _nativeSlides.Add(index, prefab);
            }
            return prefab;
        }

        /// <summary>Takes ownership of the slide controller and its sensor table before initialization.</summary>
        /// <typeparam name="T">The original slide class selected by the loader.</typeparam>
        /// <param name="folded">Source path including its multiplicity.</param>
        /// <returns>The controller receiving the loader's timing, endpoints and grade modifiers.</returns>
        internal T CreatePath<T>(in NoteLoader.FoldedSimaiNote folded) where T : SlideBase, new()
        {
            var behaviour = new T();
            var path = new SlidePlayback(behaviour);
            _paths.Add(new PlayableNote(this, folded, path));
            path.Result = Input._slideOKUpdater.Create(behaviour.IsClassic);
            if (behaviour is WifiDrop wifi)
            {
                wifi.Prepare(_wifiPositions, _wifiTransforms);
            }
            return behaviour;
        }

        /// <summary>Preserves chart order when changes in speed cause later heads to appear first.</summary>
        /// <param name="note">Newly bound pool member or slide path.</param>
        internal void Activate(PlayableNote note)
        {
            var index = _notes.Count;
            while (index > 0 && _notes[index - 1].Timing > note.Timing)
            {
                index--;
            }
            _notes.Insert(index, note);
            if (Godot.OS.IsStdOutVerbose() && note.Source != null)
            {
                Godot.GD.Print(FormattableString.Invariant($"[Pool] {note.Source.Type} {note.Timing:F5} at {Seconds:F5}"));
            }
        }

        /// <summary>Attaches a newly active guide to the converted each-line layer.</summary>
        /// <param name="guide">The pooled visual binding.</param>
        internal void Activate(EachLineDrop guide)
        {
            _guides.Add(guide);
        }

        /// <summary>Publishes the original input clock and advances the visible note window.</summary>
        /// <param name="seconds">Playback position on the chart timeline.</param>
        /// <param name="duration">Full duration supplied by the game or editor transport.</param>
        /// <returns>Whether a judgment changed the displayed counts.</returns>
        internal bool Update(float seconds, float duration)
        {
            AudioLength = duration;
            IsStart = true;
            Seconds = seconds;
            var session = PlayerSession.Instance;
            var ticks = session.FrameInputTicks > 0 ? session.FrameInputTicks : session.InputCutoffTicks;
            _clock.Update(ticks, Seconds, MajTimeline.FrameCount, session.InputCutoffTicks);
            var count = Counter.JudgeStats.TotalJudgedCount;
            Sounds.ThisFrameSec = Seconds;
            Sounds.OnPreUpdate();
            Input.OnPreUpdate();
            Pools.OnPreUpdate();
            Counter.OnPreUpdate();
            Input.OnUpdate();
            Sounds.OnLateUpdate();
            Input.OnLateUpdate();
            Counter.OnLateUpdate();
            _effects.OnLateUpdate();
            for (var i = _guides.Count - 1; i >= 0; i--)
            {
                if (_guides[i].IsDestroyed)
                {
                    _guides.RemoveAt(i);
                }
            }
            _field.Display();
            return count != Counter.JudgeStats.TotalJudgedCount;
        }

        /// <summary>Keeps the judgment effects running after the round has stopped its clock and judgments.</summary>
        internal void UpdateEffects()
        {
            _effects.OnLateUpdate();
            _field.Display();
        }

        /// <summary>Lists the slides created by the loader, including those which are not active yet.</summary>
        /// <returns>The slide controllers in creation order.</returns>
        internal SlideBase[] FindSlides()
        {
            var slides = new SlideBase[_paths.Count];
            for (var i = 0; i < slides.Length; i++)
            {
                slides[i] = _paths[i].Slide!.Behaviour;
            }
            return slides;
        }

        /// <summary>Releases the mixer channels and all pooled source note buffers.</summary>
        public void Dispose()
        {
            if (GodotObject.IsInstanceValid(_field) && _field.IsInsideTree())
            {
                _field.Unbind();
            }
            Counter.Dispose();
            Sounds?.Dispose();
            Slides.Dispose();
            Input._slideOKUpdater.Dispose();
            _effects.Dispose();
            Pools.Dispose();
            foreach (var note in _paths)
            {
                note.Dispose();
            }
            _paths.Clear();
            _touchHandler?.Clear();
            _guides.Clear();
            _notes.Clear();
        }
    }
}
