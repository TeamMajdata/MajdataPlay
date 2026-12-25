using System;
using System.Collections.Generic;
#if !GODOT
using MajdataPlay.Databases;
#endif
using MajdataPlay.Game.Notes;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Buffers;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Scenes.Game.Notes.Skins;
using MajdataPlay.Scenes.Game.Notes.Touch;
using MajdataPlay.Settings;
using MajdataPlay.Tests;
#if GODOT
using MajdataPlay.GodotPlayer;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Tests.Game.IO;
using MajdataPlay.Tests.GodotValidation;
using Sprite = Godot.Texture2D;
#else
using UnityEngine;
using Object = UnityEngine.Object;
#endif

#nullable enable
namespace MajdataPlay.Tests.Game.Notes.PlayMode.Support
{
    /// <summary>
    /// Builds the part of the gameplay scene that note behaviours depend on: the note manager with its layers and
    /// updaters, the pool, effect, audio and multi-touch managers, the object counter, a fake note controller and a skin
    /// with distinct sprites. One frame must pass after construction so that Unity runs the Start messages.
    /// </summary>
    internal sealed class GameplayRig : IDisposable
    {
        /// <summary>The index of the tap perfect sound request.</summary>
        public const int SfxTapPerfect = 0;

        /// <summary>The index of the tap great sound request.</summary>
        public const int SfxTapGreat = 1;

        /// <summary>The index of the tap good sound request.</summary>
        public const int SfxTapGood = 2;

        /// <summary>The index of the EX tap sound request.</summary>
        public const int SfxTapEx = 3;

        /// <summary>The index of the break judgment sound request.</summary>
        public const int SfxBreakJudge = 4;

        /// <summary>The index of the break perfect sound request.</summary>
        public const int SfxBreak = 5;

        /// <summary>The index of the slide sound request.</summary>
        public const int SfxSlide = 6;

        /// <summary>The index of the break slide start sound request.</summary>
        public const int SfxBreakSlide = 7;

        /// <summary>The index of the break slide judgment sound request.</summary>
        public const int SfxBreakSlideJudge = 8;

        /// <summary>The index of the touch sound request.</summary>
        public const int SfxTouch = 9;

        /// <summary>The index of the touch hold riser sound request.</summary>
        public const int SfxTouchHold = 10;

        /// <summary>The index of the firework sound request.</summary>
        public const int SfxFirework = 11;

        /// <summary>The index of the answer sound request.</summary>
        public const int SfxAnswer = 12;

        /// <summary>The index of the answer clock sound request.</summary>
        public const int SfxAnswerClock = 13;

        /// <summary>The index of the mine answer sound request.</summary>
        public const int SfxMine = 14;

        /// <summary>The index of the miss sound request.</summary>
        public const int SfxMiss = 15;

        /// <summary>Stores the trigger records published to the note manager for each test frame.</summary>
        private readonly InputClickFrame _clickFrame = new();

        /// <summary>The button states from the previous frame.</summary>
        private readonly SwitchStatus[] _previousButtonStates =
            PrivateMember.GetStaticField<SwitchStatus[]>(typeof(InputManager), "_btnStatusInPreviousFrame");

        /// <summary>The button states in the current frame.</summary>
        private readonly SwitchStatus[] _currentButtonStates =
            PrivateMember.GetStaticField<SwitchStatus[]>(typeof(InputManager), "_btnStatusInThisFrame");

        /// <summary>The sensor states from the previous frame.</summary>
        private readonly SwitchStatus[] _previousSensorStates =
            PrivateMember.GetStaticField<SwitchStatus[]>(typeof(InputManager), "_sensorStatusInPreviousFrame");

        /// <summary>The sensor states in the current frame.</summary>
        private readonly SwitchStatus[] _currentSensorStates =
            PrivateMember.GetStaticField<SwitchStatus[]>(typeof(InputManager), "_sensorStatusInThisFrame");

        /// <summary>Whether the current input frame has already been delivered.</summary>
        private bool _hasDeliveredInputFrame;

#if GODOT
        /// <summary>Creates the original note services against the Godot host without opening an output device.</summary>
        public GameplayRig()
        {
            Environment = new NoteTestEnvironment();
            try
            {
                ClearInput();
                Controller = new FakeNoteController();
                _scene = ConvertedFeedbackScene.Load(_field);
                var feedback = _scene.GetNode("NoteEffects/TouchFeedbackEffects");
                using var sourceTexture = feedback.GetMeta("feedback_texture");
                var texture = sourceTexture.As<Sprite>();
                Skin = TestSkinFactory.Create(_sprites, texture);
                _sprites.Add(texture);
                var skinManager = new SkinManager();
                PrivateMember.SetField(skinManager, "_selectedSkin", Skin);
                FillSkinCaches();
                Majdata<SkinManager>.Instance = skinManager;
                EffectManager = new NoteEffectManager(_scene);
                _playback = new NotePlayback(_field, _audio, Controller.ModInfo, null);
                PrivateMember.SetField(NoteManager, "_noteTimeProvider", Controller);
                PrivateMember.SetField(SlideUpdater, "_noteTimeProvider", Controller);
                var audio = new NoteAudioManager(name => new FakeAudioSample(name, SFXSampleType.Tap));
                PrivateMember.SetProperty(_playback, nameof(NotePlayback.Sounds), audio);
                Loader = new NoteLoader(_playback);
                SetLoaderFlags(true);
                EffectPool.Init(Loader);
                EffectManager.HoldEffects = EffectPool;
                Majdata<INoteController>.Instance = Controller;
                Majdata<NoteManager>.Instance = NoteManager;
                Majdata<NoteAudioManager>.Instance = NoteAudio;
                Majdata<ObjectCounter>.Instance = Counter;
            }
            catch
            {
                Dispose();
                throw;
            }
        }
#else
        /// <summary>Creates the gameplay objects.</summary>
        /// <param name="initializePools">Whether to initialize the note pools with zero capacity right away.</param>
        /// <param name="initializeEffects">Whether to initialize the effect pool for every key and sensor right away.</param>
        public GameplayRig(bool initializePools = true, bool initializeEffects = true)
        {
            Environment = new NoteTestEnvironment();
            try
            {
                ClearInput();
                Templates = Objects.Create("Templates").transform;
                Templates.gameObject.SetActive(false);

                Skin = TestSkinFactory.Create(Objects);
                SkinManager = CreateInactive<SkinManager>("SkinManager");
                PrivateMember.SetField(SkinManager, "_selectedSkin", Skin);
                FillSkinCaches();
                Majdata<SkinManager>.Instance = SkinManager;

                AudioOutput = CreateInactive<AudioManager>("AudioManager");
                Majdata<AudioManager>.Instance = AudioOutput;

                Runtime = Resources.Load<GameRuntime>("Databases/RuntimeDatabase");
                if (Runtime != null)
                {
                    Majdata<GameRuntime>.Instance = Runtime;
                }
                DefaultMaterial = Objects.Track(new Material(Shader.Find("Sprites/Default")));
                BreakMaterial = Objects.Track(new Material(DefaultMaterial) { name = "Break" });
                HoldShineMaterial = Objects.Track(new Material(DefaultMaterial) { name = "HoldShine" });
                Controller = new FakeNoteController()
                {
                    DefaultMaterial = DefaultMaterial,
                    BreakMaterial = BreakMaterial,
                    HoldShineMaterial = HoldShineMaterial
                };
                Majdata<INoteController>.Instance = Controller;

                Counter = CreateInactive<ObjectCounter>("ObjectCounter");
                Majdata<ObjectCounter>.Instance = Counter;
                Loader = CreateInactive<NoteLoader>("NoteLoader");
                Majdata<NoteLoader>.Instance = Loader;
                SetLoaderFlags(true);

                var fireworkHolder = Objects.Create("FireworkHolder");
                fireworkHolder.SetActive(false);
                Firework = NoteTemplates.Firework(fireworkHolder.transform);
                fireworkHolder.SetActive(true);

                TapLineTemplate = NoteTemplates.TapLine(Templates);
                StarTemplate = NoteTemplates.Star(Templates);
                TapTemplate = NoteTemplates.Tap(Templates, TapLineTemplate);
                HoldTemplate = NoteTemplates.Hold(Templates, TapLineTemplate);
                TouchTemplate = NoteTemplates.Touch(Templates);
                TouchHoldTemplate = NoteTemplates.TouchHold(Templates);
                EachLineTemplate = NoteTemplates.EachLine(Templates);
                TouchBorderTemplate = NoteTemplates.TouchBorder(Templates);
                TapEffectTemplate = NoteTemplates.TapEffect(Templates, false);
                TouchHoldEffectTemplate = NoteTemplates.TapEffect(Templates, true);
                TouchEffectTemplate = NoteTemplates.TouchEffect(Templates);
                HoldEffectTemplate = NoteTemplates.HoldEffect(Templates, DefaultMaterial);
                FeedbackTemplate = NoteTemplates.TouchFeedback(Templates);

                var notes = Objects.Create("Notes");
                for (var i = 0; i < 8; i++)
                {
                    NoteTemplates.Child($"Layer{i}", notes.transform);
                }
                NoteManager = notes.AddComponent<NoteManager>();
                SlideParent = notes.transform.GetChild(3);

                var pools = Objects.Create("Pools");
                for (var i = 0; i < 7; i++)
                {
                    NoteTemplates.Child($"Pool{i}", pools.transform);
                }
                PoolManager = pools.AddComponent<NotePoolManager>();
                PrivateMember.SetField(PoolManager, "tapPrefab", TapTemplate);
                PrivateMember.SetField(PoolManager, "holdPrefab", HoldTemplate);
                PrivateMember.SetField(PoolManager, "touchPrefab", TouchTemplate);
                PrivateMember.SetField(PoolManager, "touchHoldPrefab", TouchHoldTemplate);
                PrivateMember.SetField(PoolManager, "eachLinePrefab", EachLineTemplate);

                TapUpdater = AddUpdater<TapUpdater>(TapParent);
                HoldUpdater = AddUpdater<HoldUpdater>(HoldParent);
                TouchUpdater = AddUpdater<TouchUpdater>(TouchParent);
                TouchHoldUpdater = AddUpdater<TouchHoldUpdater>(TouchHoldParent);
                EachLineUpdater = AddUpdater<EachLineUpdater>(EachLineParent);
                SlideUpdater = AddUpdater<SlideUpdater>(SlideParent);
                SlideOKUpdater = AddUpdater<SlideOKUpdater>(SlideParent);

                TouchHandler = Objects.Add<MultTouchHandler>("MultTouchHandler");
                TouchHandler.BorderPrefab = TouchBorderTemplate;

                NoteAudio = Objects.Add<NoteAudioManager>("NoteAudioManager");

                var effects = Objects.Create("Effects");
                for (var i = 0; i < 4; i++)
                {
                    NoteTemplates.Child($"EffectLayer{i}", effects.transform);
                }
                EffectPool = effects.AddComponent<NoteEffectPool>();
                PrivateMember.SetField(EffectPool, "_tapEffectPrefab", TapEffectTemplate);
                PrivateMember.SetField(EffectPool, "_touchHoldEffectPrefab", TouchHoldEffectTemplate);
                PrivateMember.SetField(EffectPool, "_touchEffectPrefab", TouchEffectTemplate);
                PrivateMember.SetField(EffectPool, "_holdEffectPrefab", HoldEffectTemplate);
                PrivateMember.SetField(EffectPool, "_touchFeedbackEffectPrefab", FeedbackTemplate);
                EffectManager = Objects.Add<NoteEffectManager>("NoteEffectManager");

                if (initializePools)
                {
                    PoolManager.Init();
                }
                if (initializeEffects)
                {
                    EffectPool.Init();
                }
            }
            catch
            {
                Environment.Dispose();
                throw;
            }
        }
#endif

        /// <summary>Gets the isolation scope that owns all objects and restores global state.</summary>
        public NoteTestEnvironment Environment { get; }

#if !GODOT
        /// <summary>Gets the object tracker of the test.</summary>
        public TestObjects Objects => Environment.Objects;
#endif

        /// <summary>Gets the user settings installed for the test.</summary>
        public UserSetting UserSettings => Environment.UserSettings;

        /// <summary>Gets the system settings installed for the test.</summary>
        public SystemSetting SystemSettings => Environment.SystemSettings;

#if GODOT
        /// <summary>Detached engine nodes used by the fixture.</summary>
        private readonly Godot.Node _scene;

        /// <summary>Playfield owner for the production note pools.</summary>
        private readonly Playfield _field = new();

        /// <summary>Audio owner, never attached to a hardware device.</summary>
        private readonly Godot.AudioStreamPlayer _audio = new();

        /// <summary>Game and View chart adapter.</summary>
        private readonly NotePlayback _playback;

        /// <summary>Named references to the existing feedback texture, disposed with each test.</summary>
        private readonly List<Sprite> _sprites = new();

        /// <summary>Gets the test's named skin as used by the original LoadSkin assertions.</summary>
        internal CustomSkin Skin { get; }

        /// <summary>Gets the original loader containing the fixture's per-type presence flags.</summary>
        internal NoteLoader Loader { get; }

        /// <summary>Gets the typed pool manager for the playfield.</summary>
        internal NotePoolManager PoolManager => _playback.Pools;

        /// <summary>Gets the stacked borders for this test's 33 sensors.</summary>
        internal MultTouchHandler TouchHandler => _playback.TouchHandler;

        /// <summary>Gets the original slide activation queue.</summary>
        internal SlideUpdater SlideUpdater => _playback.Slides;

        /// <summary>Gets the original result dispatcher under test.</summary>
        internal SlideOKUpdater SlideOKUpdater => NoteManager._slideOKUpdater;

        /// <summary>Gets the original Tap updater under test.</summary>
        internal TapUpdater TapUpdater => NoteManager._tapUpdater;

        /// <summary>Gets the original Hold updater under test.</summary>
        internal HoldUpdater HoldUpdater => NoteManager._holdUpdater;

        /// <summary>Gets the original Touch updater under test.</summary>
        internal TouchUpdater TouchUpdater => NoteManager._touchUpdater;

        /// <summary>Gets the original TouchHold updater under test.</summary>
        internal TouchHoldUpdater TouchHoldUpdater => NoteManager._touchHoldUpdater;

        /// <summary>Gets the original EachLine updater under test.</summary>
        internal EachLineUpdater EachLineUpdater => NoteManager._eachLineUpdater;

        /// <summary>Gets the source fixture's frame and timestamp provider.</summary>
        public FakeNoteController Controller { get; }

        /// <summary>Gets the same note controller used in the game.</summary>
        public NoteManager NoteManager => _playback.Input;

        /// <summary>Gets the real per-channel sound request queue.</summary>
        public NoteAudioManager NoteAudio => _playback.Sounds;

        /// <summary>Gets the score and combo counters.</summary>
        public ObjectCounter Counter => _playback.Counter;

        /// <summary>Gets the feedback controller bound to the converted viewport data.</summary>
        public NoteEffectManager EffectManager { get; }

        /// <summary>Gets the original effect pool with all fixture channels enabled.</summary>
        public NoteEffectPool EffectPool { get; } = new();

        /// <summary>Gets the per-instance sound flags after the current frame.</summary>
        public bool[] SoundRequests => PrivateMember.GetField<bool[]>(NoteAudio, "_noteSFXPlaybackRequests");
#else
        /// <summary>Gets the inactive root that holds every template.</summary>
        public Transform Templates { get; }

        /// <summary>Gets the generated skin.</summary>
        public CustomSkin Skin { get; }

        /// <summary>Gets the skin manager that serves the generated skin.</summary>
        public SkinManager SkinManager { get; }

        /// <summary>Gets the audio manager that serves empty sound effects.</summary>
        public AudioManager AudioOutput { get; }

        /// <summary>Gets the runtime database loaded from resources, if available.</summary>
        public GameRuntime? Runtime { get; }

        /// <summary>Gets the material used for ordinary notes.</summary>
        public Material DefaultMaterial { get; }

        /// <summary>Gets the material used for break notes.</summary>
        public Material BreakMaterial { get; }

        /// <summary>Gets the material used for pressed holds.</summary>
        public Material HoldShineMaterial { get; }

        /// <summary>Gets the fake note controller that provides the chart clock.</summary>
        public FakeNoteController Controller { get; }

        /// <summary>Gets the object counter that receives judgment results.</summary>
        public ObjectCounter Counter { get; }

        /// <summary>Gets the note loader whose key flags drive pool and effect creation.</summary>
        public NoteLoader Loader { get; }

        /// <summary>Gets the firework effect.</summary>
        public FireworkDisplayer Firework { get; }

        /// <summary>Gets the note manager.</summary>
        public NoteManager NoteManager { get; }

        /// <summary>Gets the parent of slides, slide stars and slide results.</summary>
        public Transform SlideParent { get; }

        /// <summary>Gets the note pool manager.</summary>
        public NotePoolManager PoolManager { get; }

        /// <summary>Gets the parent of pooled taps.</summary>
        public Transform TapParent => PoolManager.transform.GetChild(0);

        /// <summary>Gets the parent of pooled holds.</summary>
        public Transform HoldParent => PoolManager.transform.GetChild(1);

        /// <summary>Gets the parent of pooled touches.</summary>
        public Transform TouchParent => PoolManager.transform.GetChild(4);

        /// <summary>Gets the parent of pooled touch holds.</summary>
        public Transform TouchHoldParent => PoolManager.transform.GetChild(5);

        /// <summary>Gets the parent of pooled each lines.</summary>
        public Transform EachLineParent => PoolManager.transform.GetChild(6);

        /// <summary>Gets the tap updater.</summary>
        public TapUpdater TapUpdater { get; }

        /// <summary>Gets the hold updater.</summary>
        public HoldUpdater HoldUpdater { get; }

        /// <summary>Gets the touch updater.</summary>
        public TouchUpdater TouchUpdater { get; }

        /// <summary>Gets the touch hold updater.</summary>
        public TouchHoldUpdater TouchHoldUpdater { get; }

        /// <summary>Gets the each line updater.</summary>
        public EachLineUpdater EachLineUpdater { get; }

        /// <summary>Gets the slide updater.</summary>
        public SlideUpdater SlideUpdater { get; }

        /// <summary>Gets the slide result updater.</summary>
        public SlideOKUpdater SlideOKUpdater { get; }

        /// <summary>Gets the multiple-touch border handler.</summary>
        public MultTouchHandler TouchHandler { get; }

        /// <summary>Gets the note audio manager.</summary>
        public NoteAudioManager NoteAudio { get; }

        /// <summary>Gets the effect pool.</summary>
        public NoteEffectPool EffectPool { get; }

        /// <summary>Gets the effect manager.</summary>
        public NoteEffectManager EffectManager { get; }

        /// <summary>Gets the tap guide line template.</summary>
        public GameObject TapLineTemplate { get; }

        /// <summary>Gets the slide star template.</summary>
        public GameObject StarTemplate { get; }

        /// <summary>Gets the tap template.</summary>
        public GameObject TapTemplate { get; }

        /// <summary>Gets the hold template.</summary>
        public GameObject HoldTemplate { get; }

        /// <summary>Gets the touch template.</summary>
        public GameObject TouchTemplate { get; }

        /// <summary>Gets the touch hold template.</summary>
        public GameObject TouchHoldTemplate { get; }

        /// <summary>Gets the each line template.</summary>
        public GameObject EachLineTemplate { get; }

        /// <summary>Gets the multiple-touch border template.</summary>
        public GameObject TouchBorderTemplate { get; }

        /// <summary>Gets the tap effect template.</summary>
        public GameObject TapEffectTemplate { get; }

        /// <summary>Gets the touch hold effect template.</summary>
        public GameObject TouchHoldEffectTemplate { get; }

        /// <summary>Gets the touch effect template.</summary>
        public GameObject TouchEffectTemplate { get; }

        /// <summary>Gets the hold particle effect template.</summary>
        public GameObject HoldEffectTemplate { get; }

        /// <summary>Gets the touch feedback template.</summary>
        public GameObject FeedbackTemplate { get; }

        /// <summary>Gets the sound requests of the current frame.</summary>
        public bool[] SoundRequests => PrivateMember.GetStaticField<bool[]>(typeof(NoteAudioManager), "_noteSFXPlaybackRequests");
#endif

        /// <summary>Runs one gameplay frame in the order used by the gameplay manager.</summary>
        /// <param name="sec">The chart time of the frame in seconds.</param>
        public void Step(float sec)
        {
            Controller.ThisFrameSec = sec;
            RunFrame();
        }

        /// <summary>Runs one gameplay frame with an explicit input-clock timestamp, as a real frame would have.</summary>
        /// <param name="sec">The chart time of the frame in seconds.</param>
        /// <param name="frameTicks">The <see cref="InputClock"/> timestamp of the frame.</param>
        /// <param name="inputCutoffTicks">The last input tick the frame can receive, or zero to use the frame anchor.</param>
        public void Step(float sec, long frameTicks, long inputCutoffTicks = 0)
        {
            Controller.SetFrameTime(sec, frameTicks, inputCutoffTicks);
            RunFrame();
        }

        /// <summary>Runs the frame messages in the order used by the gameplay manager.</summary>
        private void RunFrame()
        {
            PrepareInputFrame();
            _hasDeliveredInputFrame = true;
#if GODOT
            PrivateMember.SetProperty(_playback, nameof(NotePlayback.Seconds), Controller.ThisFrameSec);
#endif
            NoteAudio.OnPreUpdate();
            NoteManager.OnPreUpdate(_clickFrame.AsReadOnly());
            PoolManager.OnPreUpdate();
            NoteManager.OnUpdate();
            NoteAudio.OnLateUpdate();
            NoteManager.OnLateUpdate();
            EffectPool.OnLateUpdate();
        }

        /// <summary>Advances the raw input states and discards clicks delivered to the preceding frame.</summary>
        private void PrepareInputFrame()
        {
            if (!_hasDeliveredInputFrame)
            {
                return;
            }

            _currentButtonStates.CopyTo(_previousButtonStates, 0);
            _currentSensorStates.CopyTo(_previousSensorStates, 0);
            _clickFrame.Clear();
            _hasDeliveredInputFrame = false;
        }

        /// <summary>Sets the raw button states and supplies a click for an ordinary press edge.</summary>
        /// <param name="zone">The button.</param>
        /// <param name="previous">The state in the previous frame.</param>
        /// <param name="current">The state in the current frame.</param>
        /// <param name="clickTicks">The <see cref="InputClock"/> timestamp of the press, or zero when unknown.</param>
        public void SetButton(ButtonZone zone, SwitchStatus previous, SwitchStatus current, long clickTicks = 0)
        {
            PrepareInputFrame();
            var index = (int)zone;
            _previousButtonStates[index] = previous;
            _currentButtonStates[index] = current;
            if (zone >= ButtonZone.A1 && zone <= ButtonZone.A8)
            {
                SetPressEdge(_clickFrame.GetButtonBuffer(index), previous, current, clickTicks);
            }
        }

        /// <summary>Sets the raw sensor states and supplies a click for an ordinary press edge.</summary>
        /// <param name="area">The sensor.</param>
        /// <param name="previous">The state in the previous frame.</param>
        /// <param name="current">The state in the current frame.</param>
        /// <param name="clickTicks">The <see cref="InputClock"/> timestamp of the press, or zero when unknown.</param>
        public void SetSensor(SensorArea area, SwitchStatus previous, SwitchStatus current, long clickTicks = 0)
        {
            PrepareInputFrame();
            var index = (int)area;
            _previousSensorStates[index] = previous;
            _currentSensorStates[index] = current;
            SetPressEdge(_clickFrame.GetSensorBuffer(index), previous, current, clickTicks);
        }

        /// <summary>Replaces the clicks for a channel with the press edge implied by its raw states.</summary>
        /// <param name="clicks">The channel's pending clicks.</param>
        /// <param name="previous">The state in the previous frame.</param>
        /// <param name="current">The state in the current frame.</param>
        /// <param name="clickTicks">The press time, or zero when unknown.</param>
        private static void SetPressEdge(List<long> clicks, SwitchStatus previous, SwitchStatus current, long clickTicks)
        {
            clicks.Clear();
            if (previous == SwitchStatus.Off && current == SwitchStatus.On)
            {
                clicks.Add(clickTicks);
            }
        }

        /// <summary>Appends clicks for one game button without changing its raw states.</summary>
        /// <param name="zone">The game button.</param>
        /// <param name="clickTicks">Additional timestamps in consumption order, with unknown times last.</param>
        internal void AppendButtonClicks(ButtonZone zone, params long[] clickTicks)
        {
            PrepareInputFrame();
            _clickFrame.GetButtonBuffer((int)zone).AddRange(clickTicks);
        }

        /// <summary>Appends clicks for one sensor without changing its raw states.</summary>
        /// <param name="area">The sensor.</param>
        /// <param name="clickTicks">Additional timestamps in consumption order, with unknown times last.</param>
        internal void AppendSensorClicks(SensorArea area, params long[] clickTicks)
        {
            PrepareInputFrame();
            _clickFrame.GetSensorBuffer((int)area).AddRange(clickTicks);
        }

        /// <summary>Releases every button and sensor and invalidates clicks from the current input frame.</summary>
        public void ClearInput()
        {
            _previousButtonStates.AsSpan().Clear();
            _currentButtonStates.AsSpan().Clear();
            _previousSensorStates.AsSpan().Clear();
            _currentSensorStates.AsSpan().Clear();
            _clickFrame.Clear();
            _hasDeliveredInputFrame = false;
        }

        /// <summary>Sets every key and sensor flag of the note loader.</summary>
        /// <param name="value">The flag value.</param>
        public void SetLoaderFlags(bool value)
        {
            foreach (var name in new[] { "_isHasTap", "_isHasHold", "_isHasTouch", "_isHasTouchHold" })
            {
                var flags = PrivateMember.GetStaticField<bool[]>(typeof(NoteLoader), name);
                for (var i = 0; i < flags.Length; i++)
                {
                    flags[i] = value;
                }
            }
        }

#if GODOT
        /// <summary>Connects one original note to the test's timestamped input and real audio and score services.</summary>
        /// <typeparam name="T">Note behaviour that the original test requested.</typeparam>
        /// <returns>An attached note ready to accept the source pooling record.</returns>
        internal T Spawn<T>() where T : NoteDrop, new()
        {
            PrivateMember.SetProperty(_playback, nameof(NotePlayback.Mods), Controller.ModInfo);
            var note = _playback.CreateHead<T>();
            PrivateMember.SetField(note, "_noteController", Controller);
            PrivateMember.SetField(note, "AutoplayGrade", Controller.AutoplayGrade);
            switch (note)
            {
                case TapDrop tap:
                    Register(TapUpdater, tap);
                    break;
                case HoldDrop hold:
                    Register(HoldUpdater, hold);
                    break;
                case TouchDrop touch:
                    Register(TouchUpdater, touch);
                    break;
                case TouchHoldDrop touchHold:
                    Register(TouchHoldUpdater, touchHold);
                    break;
            }
            return note;
        }

        /// <summary>Adds a detached fixture instance to the array normally collected from the Unity hierarchy.</summary>
        /// <typeparam name="T">The original note behaviour type.</typeparam>
        /// <param name="updater">Typed frame dispatcher.</param>
        /// <param name="note">The next instantiated note.</param>
        private static void Register<T>(NoteUpdater<T> updater, T note) where T : IStateful<NoteStatus>
        {
            var notes = PrivateMember.GetField<T[]>(updater, "NoteInstances");
            Array.Resize(ref notes, notes.Length + 1);
            notes[^1] = note;
            PrivateMember.SetField(updater, "NoteInstances", notes);
        }

        /// <summary>Attaches an original slide behaviour to the converted field used by this fixture.</summary>
        /// <typeparam name="T">The concrete slide or probe from the test.</typeparam>
        /// <returns>The slide linked to the fixture clock and original autoplay settings.</returns>
        internal T SpawnSlide<T>() where T : SlideBase, new()
        {
            PrivateMember.SetProperty(_playback, nameof(NotePlayback.Mods), Controller.ModInfo);
            var path = new MajSimai.SimaiNote { Type = MajSimai.SimaiNoteType.Slide, StartPosition = 1 };
            var note = _playback.CreatePath<T>(new NoteLoader.FoldedSimaiNote(path, null, 1));
            PrivateMember.SetField(note, "_noteController", Controller);
            PrivateMember.SetField(note, "AutoplayGrade", Controller.AutoplayGrade);
            return note;
        }

        /// <summary>Resolves a slide through the source index and actual converted View prefab positions.</summary>
        /// <param name="shape">Native table name in the source slide lookup.</param>
        /// <returns>The prepared controller, before the fixture assigns its chart timing.</returns>
        /// <exception cref="KeyNotFoundException">The shape has no source prefab index.</exception>
        internal SlideDrop SpawnNative(string shape)
        {
            var index = PrivateMember.GetStaticField<IReadOnlyDictionary<string, int>>(typeof(NoteLoader), "SLIDE_PREFAB_MAP")[shape];
            var slide = SpawnSlide<SlideDrop>();
            slide.Prepare(_playback.GetPrefab(index));
            return slide;
        }

        /// <summary>Adds an original simultaneous-note guide to the typed late updater.</summary>
        /// <param name="info">Guide placement and shared distance source.</param>
        /// <returns>The current guide.</returns>
        internal EachLineDrop SpawnEachLine(EachLinePoolingInfo info)
        {
            if (PoolManager.State == ComponentState.Idle)
            {
                SetLoaderFlags(false);
                PoolManager.Init(Loader);
            }
            var line = new EachLineDrop(_playback);
            Register(EachLineUpdater, line);
            line.Init(info);
            return line;
        }

        /// <summary>Initializes a Tap note in the detached playfield.</summary>
        /// <param name="info">The original fixture's pool entry.</param>
        /// <returns>The live note under test.</returns>
        public TapDrop SpawnTap(TapPoolingInfo info)
        {
            var note = Spawn<TapDrop>();
            note.Init(info);
            return note;
        }

        /// <summary>Initializes a Hold note in the detached playfield.</summary>
        /// <param name="info">The original fixture's pool entry.</param>
        /// <returns>The live note under test.</returns>
        public HoldDrop SpawnHold(HoldPoolingInfo info)
        {
            var note = Spawn<HoldDrop>();
            note.Init(info);
            return note;
        }

        /// <summary>Initializes a Touch note in the detached playfield.</summary>
        /// <param name="info">The original fixture's pool entry.</param>
        /// <returns>The live note under test.</returns>
        public TouchDrop SpawnTouch(TouchPoolingInfo info)
        {
            var note = Spawn<TouchDrop>();
            note.Init(info);
            return note;
        }

        /// <summary>Initializes a TouchHold note in the detached playfield.</summary>
        /// <param name="info">The original fixture's pool entry.</param>
        /// <returns>The live note under test.</returns>
        public TouchHoldDrop SpawnTouchHold(TouchHoldPoolingInfo info)
        {
            var note = Spawn<TouchHoldDrop>();
            note.Init(info);
            return note;
        }
#else
        /// <summary>Instantiates a template into an active parent, which runs its Awake.</summary>
        /// <typeparam name="T">The component to return.</typeparam>
        /// <param name="template">The template.</param>
        /// <param name="parent">The active parent.</param>
        /// <returns>The component on the clone.</returns>
        public T Spawn<T>(GameObject template, Transform parent) where T : Component
        {
            var clone = Object.Instantiate(template, parent);
            return clone.GetComponent<T>();
        }

        /// <summary>Spawns and initializes a tap and registers it with the tap updater.</summary>
        /// <param name="info">The pooling information.</param>
        /// <returns>The tap.</returns>
        public TapDrop SpawnTap(TapPoolingInfo info)
        {
            var tap = Spawn<TapDrop>(TapTemplate, TapParent);
            tap.Init(info);
            TapUpdater.Init();
            return tap;
        }

        /// <summary>Spawns and initializes a hold and registers it with the hold updater.</summary>
        /// <param name="info">The pooling information.</param>
        /// <returns>The hold.</returns>
        public HoldDrop SpawnHold(HoldPoolingInfo info)
        {
            var hold = Spawn<HoldDrop>(HoldTemplate, HoldParent);
            hold.Init(info);
            HoldUpdater.Init();
            return hold;
        }

        /// <summary>Spawns and initializes a touch and registers it with the touch updater.</summary>
        /// <param name="info">The pooling information.</param>
        /// <returns>The touch.</returns>
        public TouchDrop SpawnTouch(TouchPoolingInfo info)
        {
            var touch = Spawn<TouchDrop>(TouchTemplate, TouchParent);
            touch.Init(info);
            TouchUpdater.Init();
            return touch;
        }

        /// <summary>Spawns and initializes a touch hold and registers it with the touch hold updater.</summary>
        /// <param name="info">The pooling information.</param>
        /// <returns>The touch hold.</returns>
        public TouchHoldDrop SpawnTouchHold(TouchHoldPoolingInfo info)
        {
            var touchHold = Spawn<TouchHoldDrop>(TouchHoldTemplate, TouchHoldParent);
            touchHold.Init(info);
            TouchHoldUpdater.Init();
            return touchHold;
        }

        /// <summary>Spawns and initializes an each line and registers it with the each line updater.</summary>
        /// <param name="info">The pooling information.</param>
        /// <returns>The each line.</returns>
        public EachLineDrop SpawnEachLine(EachLinePoolingInfo info)
        {
            var eachLine = Spawn<EachLineDrop>(EachLineTemplate, EachLineParent);
            eachLine.Init(info);
            EachLineUpdater.Init();
            return eachLine;
        }

        /// <summary>Creates a predefined slide template.</summary>
        /// <param name="slideType">The slide table name.</param>
        /// <param name="barCount">The number of arrow bars.</param>
        /// <param name="endPos">The key the bars run towards.</param>
        /// <returns>The template.</returns>
        public GameObject CreateSlideTemplate(string slideType, int barCount = 12, int endPos = 3)
        {
            return NoteTemplates.Slide(Templates, slideType, barCount, endPos, StarTemplate);
        }

        /// <summary>Spawns a slide from a template under the slide layer.</summary>
        /// <typeparam name="T">The slide component type.</typeparam>
        /// <param name="template">The slide template.</param>
        /// <returns>The slide.</returns>
        public T SpawnSlide<T>(GameObject template) where T : Component
        {
            return Spawn<T>(template, SlideParent);
        }

        /// <summary>Gets the number of slide stars created under the slide layer.</summary>
        public int SlideStarCount
        {
            get
            {
                var count = 0;
                foreach (Transform child in SlideParent)
                {
                    if (child.name.StartsWith(StarTemplate.name))
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        /// <summary>Gets a slide star created under the slide layer, in creation order.</summary>
        /// <param name="index">The zero-based star index.</param>
        /// <returns>The star transform.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Fewer stars exist.</exception>
        public Transform SlideStar(int index)
        {
            foreach (Transform child in SlideParent)
            {
                if (child.name.StartsWith(StarTemplate.name) && index-- == 0)
                {
                    return child;
                }
            }
            throw new ArgumentOutOfRangeException(nameof(index));
        }

#endif
        /// <summary>Registers slides with the slide updater and the slide results with the slide result updater.</summary>
        /// <param name="slides">The slides with the time they become active.</param>
        public void RegisterSlides(params (SlideBase Slide, float AppearTiming)[] slides)
        {
            var infos = new SlideQueueInfo[slides.Length];
            for (var i = 0; i < slides.Length; i++)
            {
                infos[i] = new SlideQueueInfo()
                {
                    Index = i,
                    AppearTiming = slides[i].AppearTiming,
                    SlideObject = slides[i].Slide
                };
            }
            SlideUpdater.AddSlideQueueInfos(infos);
            SlideUpdater.Init();
#if !GODOT
            SlideOKUpdater.Init();
#endif
        }

        /// <summary>Creates tap pooling information.</summary>
        /// <param name="startPos">The key from 1 to 8.</param>
        /// <param name="timing">The judge timing in seconds.</param>
        /// <param name="isBreak">Whether the note is a break.</param>
        /// <param name="isEach">Whether the note is an each note.</param>
        /// <param name="isEx">Whether the note is an EX note.</param>
        /// <param name="isMine">Whether the note is a mine.</param>
        /// <param name="isStar">Whether the note is a slide star head.</param>
        /// <param name="isDouble">Whether the star head is a double star.</param>
        /// <param name="index">The queue index on its key.</param>
        /// <param name="binding">The optional each line binding.</param>
        /// <returns>The information.</returns>
        public static TapPoolingInfo TapInfo(int startPos = 1,
                                             float timing = 1f,
                                             bool isBreak = false,
                                             bool isEach = false,
                                             bool isEx = false,
                                             bool isMine = false,
                                             bool isStar = false,
                                             bool isDouble = false,
                                             long index = 0,
                                             EachLineBinding? binding = null)
        {
            return new TapPoolingInfo()
            {
                StartPos = startPos,
                Timing = timing,
                AppearTiming = timing - 1f,
                Speed = 7.5f,
                NoteSortOrder = 100,
                IsBreak = isBreak,
                IsEach = isEach,
                IsEX = isEx,
                IsMine = isMine,
                IsStar = isStar,
                IsDouble = isDouble,
                RotateSpeed = 90f,
                QueueInfo = new TapQueueInfo()
                {
                    Index = index,
                    KeyIndex = startPos
                },
                EachLineBinding = binding
            };
        }

        /// <summary>Creates hold pooling information.</summary>
        /// <param name="startPos">The key from 1 to 8.</param>
        /// <param name="timing">The judge timing in seconds.</param>
        /// <param name="length">The hold length in seconds.</param>
        /// <param name="isBreak">Whether the note is a break.</param>
        /// <param name="isEach">Whether the note is an each note.</param>
        /// <param name="isEx">Whether the note is an EX note.</param>
        /// <param name="isMine">Whether the note is a mine.</param>
        /// <param name="index">The queue index on its key.</param>
        /// <returns>The information.</returns>
        public static HoldPoolingInfo HoldInfo(int startPos = 1,
                                               float timing = 1f,
                                               float length = 1f,
                                               bool isBreak = false,
                                               bool isEach = false,
                                               bool isEx = false,
                                               bool isMine = false,
                                               long index = 0)
        {
            return new HoldPoolingInfo()
            {
                StartPos = startPos,
                Timing = timing,
                AppearTiming = timing - 1f,
                Speed = 7.5f,
                NoteSortOrder = 100,
                LastFor = length,
                IsBreak = isBreak,
                IsEach = isEach,
                IsEX = isEx,
                IsMine = isMine,
                QueueInfo = new TapQueueInfo()
                {
                    Index = index,
                    KeyIndex = startPos
                }
            };
        }

        /// <summary>Creates touch pooling information.</summary>
        /// <param name="area">The sensor.</param>
        /// <param name="timing">The judge timing in seconds.</param>
        /// <param name="isBreak">Whether the note is a break.</param>
        /// <param name="isEach">Whether the note is an each note.</param>
        /// <param name="isMine">Whether the note is a mine.</param>
        /// <param name="isFirework">Whether the note triggers a firework.</param>
        /// <param name="group">The optional touch group.</param>
        /// <param name="index">The queue index on its sensor.</param>
        /// <returns>The information.</returns>
        public static TouchPoolingInfo TouchInfo(SensorArea area = SensorArea.C,
                                                 float timing = 1f,
                                                 bool isBreak = false,
                                                 bool isEach = false,
                                                 bool isMine = false,
                                                 bool isFirework = false,
                                                 TouchGroup? group = null,
                                                 long index = 0)
        {
            return new TouchPoolingInfo()
            {
                StartPos = 1,
                Timing = timing,
                AppearTiming = timing - 1f,
                Speed = 7.5f,
                NoteSortOrder = 100,
                SensorPos = area,
                AreaPos = area.ToString()[0],
                IsBreak = isBreak,
                IsEach = isEach,
                IsMine = isMine,
                IsFirework = isFirework,
                GroupInfo = group,
                QueueInfo = new TouchQueueInfo()
                {
                    Index = index,
                    SensorPos = area
                }
            };
        }

        /// <summary>Creates touch hold pooling information.</summary>
        /// <param name="area">The sensor.</param>
        /// <param name="timing">The judge timing in seconds.</param>
        /// <param name="length">The hold length in seconds.</param>
        /// <param name="isBreak">Whether the note is a break.</param>
        /// <param name="isEach">Whether the note is an each note.</param>
        /// <param name="isMine">Whether the note is a mine.</param>
        /// <param name="isFirework">Whether the note triggers a firework.</param>
        /// <param name="group">The optional head touch group.</param>
        /// <param name="bodyGroup">The optional body touch hold group.</param>
        /// <param name="index">The queue index on its sensor.</param>
        /// <returns>The information.</returns>
        public static TouchHoldPoolingInfo TouchHoldInfo(SensorArea area = SensorArea.C,
                                                         float timing = 1f,
                                                         float length = 1f,
                                                         bool isBreak = false,
                                                         bool isEach = false,
                                                         bool isMine = false,
                                                         bool isFirework = false,
                                                         TouchGroup? group = null,
                                                         TouchHoldGroup? bodyGroup = null,
                                                         long index = 0)
        {
            return new TouchHoldPoolingInfo()
            {
                StartPos = 1,
                Timing = timing,
                AppearTiming = timing - 1f,
                Speed = 7.5f,
                NoteSortOrder = 100,
                LastFor = length,
                SensorPos = area,
                AreaPos = area.ToString()[0],
                IsBreak = isBreak,
                IsEach = isEach,
                IsMine = isMine,
                IsFirework = isFirework,
                GroupInfo = group,
                TouchHoldGroupInfo = bodyGroup,
                QueueInfo = new TouchQueueInfo()
                {
                    Index = index,
                    SensorPos = area
                }
            };
        }

        /// <summary>Destroys the gameplay objects and restores the global state.</summary>
        public void Dispose()
        {
#if GODOT
            EffectPool.Dispose();
            _playback?.Dispose();
            EffectManager?.Dispose();
            _scene?.Free();
            foreach (var sprite in _sprites)
            {
                sprite.Dispose();
            }
            _field.Free();
            _audio.Free();
            Environment.Dispose();
#else
            Environment.Dispose();
#endif
        }

#if !GODOT
        /// <summary>Creates a component on an inactive object so that none of its messages run.</summary>
        /// <typeparam name="T">The component type.</typeparam>
        /// <param name="name">The object name.</param>
        /// <returns>The component.</returns>
        private T CreateInactive<T>(string name) where T : Component
        {
            var gameObject = Objects.Create(name);
            gameObject.SetActive(false);
            return gameObject.AddComponent<T>();
        }

        /// <summary>Creates an updater whose note list root is the given transform.</summary>
        /// <typeparam name="T">The updater type.</typeparam>
        /// <param name="root">The parent of the notes it updates.</param>
        /// <returns>The updater.</returns>
        private T AddUpdater<T>(Transform root) where T : Component
        {
            var updater = Objects.Add<T>(typeof(T).Name);
            PrivateMember.SetField(updater, "_noteListRoot", root);
            return updater;
        }

#endif
        /// <summary>Fills the static sprite caches the skin manager normally fills when a skin loads.</summary>
        private void FillSkinCaches()
        {
            Fill("_tapLines", Skin.TapLine_Normal, Skin.TapLine_Each, Skin.TapLine_Break);
            Fill("_starLines", Skin.TapLine_Slide, Skin.TapLine_Each, Skin.TapLine_Break);
            Fill("_holdEnds", Skin.HoldEndPoint_Normal, Skin.HoldEndPoint_Each, Skin.HoldEndPoint_Break);
            Fill("_touchHoldFans", Skin.TouchHold[0], Skin.TouchHold[1], Skin.TouchHold[2], Skin.TouchHold[3]);
            Fill("_touchHoldBreakFans", Skin.TouchHold_Break[0], Skin.TouchHold_Break[1], Skin.TouchHold_Break[2], Skin.TouchHold_Break[3]);
            Fill("_touchHoldMineFans", Skin.TouchHold_Mine[0], Skin.TouchHold_Mine[1], Skin.TouchHold_Mine[2], Skin.TouchHold_Mine[3]);
            Fill("_touchHoldBreakMineFans", Skin.TouchHold_Break_Mine[0], Skin.TouchHold_Break_Mine[1], Skin.TouchHold_Break_Mine[2], Skin.TouchHold_Break_Mine[3]);
        }

        /// <summary>Writes sprites into a static sprite cache of the skin manager.</summary>
        /// <param name="field">The cache field name.</param>
        /// <param name="sprites">The sprites in cache order.</param>
        private static void Fill(string field, params Sprite?[] sprites)
        {
            var cache = PrivateMember.GetStaticField<Sprite?[]>(typeof(SkinManager), field);
            for (var i = 0; i < sprites.Length; i++)
            {
                cache[i] = sprites[i];
            }
        }
    }
}
