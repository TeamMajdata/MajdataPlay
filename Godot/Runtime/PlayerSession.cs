#nullable enable
using Cysharp.Threading.Tasks;
using Godot;
using MajdataPlay.Settings.Sync;
using MajdataPlay.Collections;
using MajdataPlay.GodotPlayer.Layout;
using MajdataPlay.IO;
using MajdataPlay.Import;
using MajdataPlay.Recording;
using MajdataPlay.ResourceUpdate;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Scenes.Game.Parsing;
using MajdataPlay.Settings;
using MajdataPlay.i18n;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.List;
using MajdataPlay.Threading;
using TaskTracker = MajdataPlay.Threading.TaskTracker;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using FileSystem = MajdataPlay.IO.Storage.FileSystem;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Owns the local player, catalog and input snapshot across converted scene lifetimes.</summary>
    public sealed partial class PlayerSession : Node
    {
        /// <summary>Gets the current application instance.</summary>
        internal static PlayerSession Instance { get; private set; } = null!;

        /// <summary>Gets the scene used by the shared import controller.</summary>
        internal static MajScenes CurrentScene => Instance?._scene ?? default;

#if GODOT_PC
        /// <summary>Notifies the original desktop integration when the scene has acquired its controls.</summary>
        internal static event EventHandler<(MajScenes NewScene, MajScenes OldScene)>? OnSceneChanged;
#endif

        /// <summary>Gets the Godot dispatcher for texture creation after background I/O.</summary>
        internal static SynchronizationContext MainThread { get; private set; } = null!;

        /// <summary>Gets or sets the Godot storage root before the first scene opens the score database.</summary>
        public string DataDirectory { get; set; } = "user://";

        /// <summary>Editor-only transport created lazily on entering View.</summary>
        private ViewHost? _viewHost;

        /// <summary>Gets the persistent media and listener for the current editor session.</summary>
        internal ViewHost EditorView => _viewHost ??= new ViewHost();

        /// <summary>Original account heartbeat scheduling from the Unity update loop.</summary>
        private readonly GameUpdater _updater = new();

        /// <summary>Original frame counters bound to the persistent secondary screen.</summary>
        private RuntimeInfoDisplayer? _runtimeInfo;

        /// <summary>Controls outstanding storage work during application shutdown.</summary>
        private readonly CancellationTokenSource _shutdown = new();

        /// <summary>Gets the initial resource check and service startup observed by the Init scene, whose failures are logged.</summary>
        internal Task LoadingSkin { get; private set; } = Task.CompletedTask;

        /// <summary>The upper background retained with the selected skin.</summary>
        private TextureRect? _upperDisplay;

        /// <summary>Updates the retained upper display after an account or skin change.</summary>
        /// <param name="sender">The original skin manager.</param>
        /// <param name="skin">Newly loaded skin.</param>
        private void OnSkinChanged(SkinManager sender, Scenes.Game.Notes.Skins.CustomSkin skin)
        {
            if (_upperDisplay != null)
            {
                _upperDisplay.Texture = skin.SubDisplay;
                _motion.ApplySkin(skin);
            }
        }

        /// <summary>Whether the original mobile lifecycle, extraction and update rules apply to this player.</summary>
        private bool _mobileResources;

        /// <summary>The writable data root that receives the packaged mobile resources.</summary>
        private string _storage = string.Empty;

        /// <summary>Gets the repository asset root used by the Unity resource loaders.</summary>
        internal string Assets { get; private set; } = string.Empty;

#if GODOT_PC
        /// <summary>Original diagnostic LED ring attached to the persistent global canvas.</summary>
        private DummyLedRenderer _dummyLedRenderer = null!;
#endif

        /// <summary>Enables configured cabinet devices outside isolated player tests.</summary>
        public bool UseCabinetDevices { get; set; } = true;

        /// <summary>Gets the input adapter shared by the scenes.</summary>
        internal GodotInput Controls { get; } = new();

        /// <summary>Gets the input timestamp paired with this frame's unscaled time sample.</summary>
        internal long FrameInputTicks { get; private set; }

        /// <summary>Gets the last timestamp included in the input snapshot before rendering.</summary>
        internal long InputCutoffTicks { get; private set; }

        /// <summary>Gets or sets the account or library refresh spanning the converted Empty scene.</summary>
        internal Task LibraryTransition { get; set; } = Task.CompletedTask;

        /// <summary>Gets the active source collection controller after the library is ready.</summary>
        internal CollectionListManager Catalog { get; private set; } = null!;

        /// <summary>Gets the collection for the current difficulty and song ordering.</summary>
        internal SongCollection Songs => Catalog?.SelectedCollection ?? SongStorage.WorkingCollection;

        /// <summary>Gets the current local or cached library entry.</summary>
        internal ISongDetail Song => Songs.Current;

        /// <summary>Gets or sets the selected chart slot.</summary>
        internal ChartLevel Level
        {
            get => MajEnv.RuntimeConfig.List.SelectedDiff;
            set => MajEnv.RuntimeConfig.List.SelectedDiff = value;
        }

        /// <summary>Gets the same editable search criteria as the Unity list.</summary>
        internal SongOrder Order => MajEnv.RuntimeConfig.List.OrderBy;

        /// <summary>Gets or sets the queue that owns practice ranges, courses and their results.</summary>
        internal GameInfo? Round
        {
            get => Majdata<GameInfo>.Instance;
            set => Majdata<GameInfo>.Instance = value;
        }

        /// <summary>Gets the scale from Unity world units to logical canvas pixels.</summary>
        internal float PixelsPerUnit { get; private set; }

        /// <summary>Resolution of the application's default portrait layout.</summary>
        private Vector2I _portrait;

        /// <summary>Reference resolution of the current Unity orientation, independent of render scale.</summary>
        private Vector2I _reference;

        /// <summary>Last window size used to configure the Godot render target.</summary>
        private Vector2I _targetSize;

        /// <summary>Source screen layout shared between persistent and scene-local canvases.</summary>
        private readonly DisplayLayout _layout = new();

        /// <summary>Current canvas bound by the scene entry point.</summary>
        private Control _canvas = null!;

        /// <summary>The exported camera height in world units.</summary>
        private float _cameraHeight;

        /// <summary>The persistent background canvas from Init.</summary>
        private Control? _backgroundCanvas;

        /// <summary>Sensor renderer from the persistent Unity IOManager.</summary>
        private DummyTouchPanelRenderer _sensors = null!;

        /// <summary>Projected original meshes in cabinet coordinates.</summary>
        private Node2D _sensorRoot = null!;

        /// <summary>The source radius diagnostic, allocated on its first active sample.</summary>
        private TouchRadiusOverlay? _touchRadiusOverlay;

        /// <summary>Source input feedback for the current gameplay scene.</summary>
        internal NoteEffectManager? NoteEffects { get; private set; }

        /// <summary>Gets the current main display in viewport coordinates.</summary>
        internal Rect2 Display { get; private set; }

        /// <summary>The looping Unity menu background retained across scenes.</summary>
        private VideoStreamPlayer? _background;

        /// <summary>The original persistent loading canvas.</summary>
        private Control _transition = null!;

        /// <summary>Gets whether the original loading canvas is still covering the incoming scene.</summary>
        internal bool IsTransitionVisible => _transition.Visible;

        /// <summary>Gets whether the radial transition still covers the button ring.</summary>
        internal bool IsOuterRingCovered => _motion.IsOuterRingCovered;

        /// <summary>Animation tracks bound to the original global loading canvas.</summary>
        private SceneTransition _motion = null!;

        /// <summary>Current navigation operation, observed even when a source controller does not await it.</summary>
        private Task _navigation = Task.CompletedTask;

        /// <summary>Gets the scene that initiated the active navigation.</summary>
        internal MajScenes LastScene { get; private set; }

        /// <summary>Gets the current scene, used to map the confirm key.</summary>
        private MajScenes _scene;

        /// <summary>Suppresses navigation until the destination enters the scene tree.</summary>
        private bool _changing;

        /// <summary>The last scene that completed <see cref="Enter"/>.</summary>
        private Node? _entered;

        /// <summary>Outstanding recording stop operation at a navigation boundary.</summary>
        private Task? _recordingSave;

        /// <summary>Destination held while a take is being finalized.</summary>
        private MajScenes _afterSave;

        /// <summary>Title storage work that still needs the main thread before the databases can close.</summary>
        private Task? _stoppingTitle;

        /// <summary>Process status retained while the recording and mixer drain.</summary>
        private int _exitCode;

        /// <summary>Guards repeated desktop close requests during mixer shutdown.</summary>
        private bool _quitting;

        /// <summary>True once shutdown has started, including the last mixer drain.</summary>
        internal bool IsQuitting => _quitting;

        /// <summary>Tracks whether the application initialized the storage services.</summary>
        private bool _initialized;

        /// <summary>Covers being decoded, shared by the slots showing the same song. Only used on the main thread.</summary>
        private readonly Dictionary<string, Task<Texture2D?>> _pendingCovers = new(StringComparer.Ordinal);

        /// <summary>Provides the original UI font for converted label controls.</summary>
        private readonly Theme _theme = new();

#if TOOLS
        /// <summary>Reads the active scene only on the owning thread of the editor-hosted player.</summary>
        /// <returns>The current scene file path, unsaved scene name or no-scene marker.</returns>
        internal static string GetScenePath()
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            var scene = tree?.CurrentScene;
            if (scene == null)
            {
                return "No active scene";
            }
            var path = scene.SceneFilePath;
            return string.IsNullOrEmpty(path) ? scene.Name + " (unsaved)" : path;
        }
#endif

        /// <summary>Initializes the checkout resources before the first scene loads.</summary>
        public override void _Ready()
        {
            Instance = this;
#if TOOLS
            TaskTracker.ReadActiveScene = GetScenePath;
            TaskTracker.InitializeRuntime();
#endif
            GetTree().AutoAcceptQuit = false;
#if GODOT_ANDROID || GODOT_IOS
            Input.JoyConnectionChanged += Controls.OnJoyConnectionChanged;
#endif
            GetWindow().FilesDropped += OnFilesDropped;
            _portrait = GetWindow().ContentScaleSize;
            _reference = _portrait;
            MainThread = SynchronizationContext.Current ?? throw new InvalidOperationException("No Godot synchronization context.");
            if (OS.IsDebugBuild() && OS.HasEnvironment("MAJDATA_TEST_PROFILE"))
            {
                DataDirectory = OS.GetEnvironment("MAJDATA_TEST_PROFILE");
            }
            _storage = ProjectSettings.GlobalizePath(DataDirectory);
            var files = new HostFiles(_storage);
            Assets = files.Assets;
            _mobileResources = files.UsesMobilePack;
            var transportAssets = OS.HasFeature("editor") ? ProjectSettings.GlobalizePath("res://") + "../Assets" : Assets;
            CurlLibrary.Initialize(transportAssets);
            TrackDecoder.Initialize(files.Bass);
            VideoSurface.Initialize(files.FFmpeg);
            SlideDataBuilder.InitializeSlideAreaLookup();
            _theme.DefaultFont = GD.Load<FontFile>("res://Assets/Fonts/General/SourceHanSans-Medium.ttc");
        }

        /// <summary>Captures the global camera and touch geometry before Init is unloaded.</summary>
        /// <param name="root">The converted Init scene.</param>
        internal void InitializeCabinet(Node root)
        {
            _transition = root.GetNode<Control>("GlobalCanvas");
            _motion = new SceneTransition(root);
            SQLitePCL.Batteries_V2.Init();
            MajEnv.RootDirectory = FileSystem.Directory.Create(ProjectSettings.GlobalizePath(DataDirectory));
            MajEnv.GlobalCT = _shutdown.Token;
            MajEnv.InitializeHost(Assets, _mobileResources);
            GameManager.ApplyLaunchMode();
            var audio = root.GetNode("AudioManager");
            audio.Reparent(this, false);
            Majdata<AudioManager>.Instance = new AudioManager(audio);
            FileSystemFFmpegOutputFileOpener.Install();
            var skins = new SkinManager();
            Majdata<SkinManager>.Instance = skins;
            skins.OnSkinChanged += OnSkinChanged;
            LoadingSkin = LoadAssetsAsync(root, skins, _shutdown.Token);
#if GODOT_PC
            GameManager.ApplyScreenConfig(GetWindow());
            Rendering.VulkanLowLatencyVSync.Install();
#endif
            GameManager.ApplyRenderingSettings();
            _initialized = true;
#if GODOT_PC
            if (DataDirectory == "user://" && DisplayServer.GetName() != "headless")
            {
                DiscordManager.Init();
            }
            if (UseCabinetDevices)
            {
                IODetector.Init();
            }
            CabinetLed.Init();
            _dummyLedRenderer = new DummyLedRenderer(root.GetNode("GlobalCanvas/Main_Display/DummyLed"));
#endif
            _sensorRoot = root.GetNode<Node2D>("IOManager");
            InputManager.Init(_sensorRoot);
            _sensors = new DummyTouchPanelRenderer(_sensorRoot);
            _sensorRoot.ZIndex = (int)RenderingServer.CanvasItemZMax - 1;
#if GODOT_PC
            OutputManager.Init();
#endif
            var camera = root.GetNode<Camera3D>("Main Camera");
            PixelsPerUnit = GetViewport().GetVisibleRect().Size.Y / camera.Size;
        }

        /// <summary>Runs the original resource check before starting the services that read its files.</summary>
        /// <param name="root">The Init scene carrying the original loading message.</param>
        /// <param name="skins">Shared skin loader.</param>
        /// <param name="token">Cancelled during application shutdown.</param>
        /// <returns>The startup task observed by Init; failures are logged so that startup continues.</returns>
        /// <exception cref="OperationCanceledException">The application closed during startup.</exception>
        private async Task LoadAssetsAsync(Node root, SkinManager skins, CancellationToken token)
        {
            if (_mobileResources || !OS.HasFeature("editor"))
            {
                var label = root.GetNode<Label>("GlobalCanvas/Main_Display/Text (TMP)");
                void Show(ProgressReport report)
                {
                    // A report posted by a worker may arrive after the player started to quit.
                    if (!token.IsCancellationRequested && IsInstanceValid(label))
                    {
                        label.Text = report.ToString();
                    }
                }
                var progress = new ProgressReporter(Show);
                var budget = new FrameBudget();
                try
                {
                    if (_mobileResources)
                    {
                        var installation = new Progress<ProgressReport>(Show);
                        await MobileAssets.InstallAsync(_storage, installation, token);
                        if (MajEnv.AssetsDirectory.Exists)
                        {
                            await MobileResourceChecker.CheckAsync(progress, budget, token);
                        }
                        else
                        {
                            await MobileResourceImporter.ImportAsync(progress, budget, token);
                        }
                    }
#if GODOT_PC
                    else
                    {
                        await DesktopResourceChecker.CheckAsync(progress, budget, token);
                    }
#endif
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Diagnostics.MajDebug.LogError(nameof(GameManager), $"Resource check failed:\n{error}");
                }
                finally
                {
                    Show(default);
                }
            }
            token.ThrowIfCancellationRequested();
            RunStep(nameof(AudioManager), MajInstances.AudioManager.Init);
            Localization.Init();
            var display = MajEnv.UserSettings.Display;
            display.Language = Localization.Restore(display.Language, SystemLocale.GetLanguage(OS.GetLocale()).ToLocale());
            RunStep(nameof(Recorder), Recorder.Init);
            try
            {
                await skins.InitAsync();
            }
            catch (Exception error)
            {
                Diagnostics.MajDebug.LogException(nameof(SkinManager), error);
            }
        }

        /// <summary>Runs one step of startup or shutdown whose failure must not prevent the following steps.</summary>
        /// <param name="tag">The service named in the log.</param>
        /// <param name="step">The step to run.</param>
        private static void RunStep(string tag, Action step)
        {
            try
            {
                step();
            }
            catch (Exception error)
            {
                Diagnostics.MajDebug.LogException(tag, error);
            }
        }

        /// <summary>Transfers the converted DontDestroyOnLoad canvas to the session tree.</summary>
        /// <param name="canvas">The persistent canvas from the Init scene.</param>
        internal void RetainBackground(Control canvas)
        {
            _transition.Reparent(this, false);
            _transition.ZIndex = (int)RenderingServer.CanvasItemZMax;
            var skins = MajInstances.SkinManager;
            if (skins.IsInited)
            {
                _motion.ApplySkin(skins.SelectedSkin);
            }
            SetLoadingText(string.Empty);
            canvas.Reparent(this, false);
            _sensorRoot.Reparent(this, false);
            _backgroundCanvas = canvas;
            _layout.Apply(canvas);
            canvas.ZIndex = -BackdropCapture.TransparentQueue;
            // Both Sub_Display rectangles originate from the same Init canvas geometry.
            // Keep diagnostics outside the loading canvas's fade and visibility changes.
            var info = _transition.GetNode<Label>("Sub_Display/RuntimeInfoDisplayer");
            info.Reparent(canvas.GetNode<Control>("Sub_Display"), false);
            _runtimeInfo = new RuntimeInfoDisplayer(info);
            _upperDisplay = canvas.GetNode<TextureRect>("Sub_Display/BG");
            if (skins.IsInited)
            {
                _upperDisplay.Texture = skins.SelectedSkin.SubDisplay;
            }
            _background = canvas.GetNode<VideoStreamPlayer>("Main_Display/GlobalBackgroundVideo/BG");
            _background.Play();
        }

        /// <summary>Acquires the scene's display rectangles and activates input for the new scene.</summary>
        /// <param name="root">The root of the converted scene.</param>
        internal void Enter(Node root)
        {
            LastScene = _scene;
            _scene = Enum.Parse<MajScenes>(root.Name.ToString());
#if TOOLS
            TaskTracker.UpdateActiveScene();
            TaskTracker.ClearCompleted();
#endif
            var canvasPath = _scene switch
            {
                MajScenes.Init => "GlobalCanvas",
                MajScenes.View => "Main_Display",
                _ => "CanvasTemplate"
            };
            var window = GetWindow();
            var view = _scene == MajScenes.View;
            var size = view ? root.GetMeta("reference_size").AsVector2I() : _portrait;
            if (_reference != size)
            {
                _reference = size;
                if (DisplayServer.GetName() != "headless" && window.Mode == Window.ModeEnum.Windowed)
                {
                    window.Size = new Vector2I(window.Size.Y, window.Size.X);
                }
            }
            RefreshTarget(true);
            var canvas = root.GetNode<Control>(canvasPath);
            canvas.Theme = _theme;
            SceneControls.BindControls(canvas);
            root.TreeExiting += SceneControls.ReleaseControls;
            foreach (var item in canvas.FindChildren("*", nameof(Label), true, false))
            {
                if (item is Label label && label.HasMeta("language_key"))
                {
                    label.Text = label.GetMeta("language_key").AsString().i18n();
                }
            }
            _canvas = canvas;
            _cameraHeight = root.GetNode<Camera3D>("Main Camera").Size;
            if (view)
            {
                Display = canvas.GetGlobalRect();
                PixelsPerUnit = window.GetVisibleRect().Size.Y / _cameraHeight;
                PositionSensors();
                GodotInput.Configure(_scene, Vector4.Zero);
            }
            else
            {
                RefreshLayout(true);
            }
            if (_background != null)
            {
                _background.Visible = _scene is not (MajScenes.Game or MajScenes.Test or MajScenes.View or MajScenes.SlideTest);
                _background.Paused = !_background.Visible;
            }
            if (_scene is MajScenes.Game or MajScenes.View or MajScenes.SlideTest)
            {
                NoteEffects = new NoteEffectManager(root);
                root.TreeExiting += ReleaseEffects;
            }
#if GODOT_PC
            CabinetLed.SetCabinetLight(1f);
#endif
            Controls.Reset();
            if (root is IUiInputRoot handler)
            {
                UiInputRouter.Register(handler, root);
                root.TreeExiting += () => UiInputRouter.Unregister(handler);
            }
            _entered = root;
            _changing = false;
#if GODOT_PC
            OnSceneChanged?.Invoke(this, (_scene, LastScene));
#endif
            GD.Print($"[Scene] {_scene}");
        }

        /// <summary>Releases callbacks before the converted effect parent leaves the tree.</summary>
        private void ReleaseEffects()
        {
            NoteEffects?.Dispose();
            NoteEffects = null;
        }

        /// <summary>Reconfigures the physical output separately from Unity's logical canvas size.</summary>
        /// <param name="force">Whether the settings or display orientation changed without a resize.</param>
        internal void RefreshTarget(bool force)
        {
            var window = GetWindow();
            if (!force && window.Size == _targetSize)
            {
                return;
            }
            _targetSize = window.Size;
            GameManager.ApplyRenderTarget(window, _reference, _scene == MajScenes.View);
            SceneControls.RefreshCapture();
        }

        /// <summary>Updates the original display and cover rectangles and their corresponding touch mapping.</summary>
        /// <param name="entering">Whether a new scene has just bound its canvas.</param>
        private void RefreshLayout(bool entering)
        {
            var rendering = MajEnv.SystemSettings.Rendering;
            var changed = _layout.Refresh(GetWindow(), _portrait, rendering);
            if (!changed && !entering)
            {
                return;
            }
            _layout.Apply(_canvas);
            if (_backgroundCanvas != null)
            {
                _layout.Apply(_backgroundCanvas);
            }
            if (_transition != null && _transition != _canvas)
            {
                _layout.Apply(_transition);
            }
            var main = _canvas.GetNode<Control>("Main_Display");
            var root = _canvas.GetParent();
            if (_scene == MajScenes.Game)
            {
                main.RotationDegrees = 90 * (int)rendering.GameplayScreenRotationAngle;
            }
            var scale = _layout.Scale;
            var size = main.Size * scale;
            var center = main.GetGlobalTransform() * (main.Size / 2);
            Display = new Rect2(center - size / 2, size);
            PixelsPerUnit = _portrait.Y * scale.Y / _cameraHeight;
            if (_scene == MajScenes.Game)
            {
                root.GetNode<Playfield>("Notes").RefreshLayout();
                ((GameScene)root).RefreshEffect();
                NoteEffects?.RefreshLayout();
            }
            else if (_scene == MajScenes.SlideTest)
            {
                root.GetNode<Playfield>("Notes").RefreshLayout();
                NoteEffects?.RefreshLayout();
            }
            else if (_scene == MajScenes.Test)
            {
                var objects = root.GetNode<Node2D>("Objects");
                objects.Position = center;
                objects.Scale = scale;
            }
            var top = Vector4.Zero;
            if (_canvas.GetNodeOrNull<Control>("Sub_Display") is { } sub)
            {
                var bounds = sub.GetGlobalRect().Abs();
                var origin = Display.GetCenter();
                var start = (bounds.Position - origin) / PixelsPerUnit;
                var end = (bounds.End - origin) / PixelsPerUnit;
                top = new Vector4(start.X, -start.Y, end.X, -end.Y);
            }
            PositionSensors();
            SceneControls.RefreshCapture();
            GodotInput.Configure(_scene, top);
        }

        /// <summary>Converts the original input-plane axes to the active Godot canvas.</summary>
        private void PositionSensors()
        {
            _sensorRoot.Position = Display.GetCenter();
            _sensorRoot.Scale = new Vector2(PixelsPerUnit, -PixelsPerUnit);
            _touchRadiusOverlay?.Place(_sensorRoot.Transform);
        }

        /// <summary>Waits for one published engine frame without blocking the main dispatcher.</summary>
        /// <param name="token">Lifetime of the source scene.</param>
        /// <returns>Completion at the next process-frame boundary.</returns>
        /// <exception cref="OperationCanceledException">The scene has closed.</exception>
        internal async Task NextFrameAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            token.ThrowIfCancellationRequested();
        }

        /// <summary>Shows SceneSwitcher's loading overlay and waits for the original closing motion.</summary>
        /// <returns>The lifetime of the current close operation.</returns>
        internal async Task FadeInAsync()
        {
            SetLoadingText(string.Empty);
            await _motion.PlayAsync(true);
#if GODOT_PC
            if (_motion.IsClosing)
            {
                CabinetLed.SetAllLight(_motion.LoadingLight);
                CabinetLed.SetCabinetLight(0.5f);
            }
#endif
        }

        /// <summary>Reveals the current scene and resets the cabinet lights without waiting for the motion.</summary>
        internal void FadeOut()
        {
            _ = _motion.PlayAsync(false);
#if GODOT_PC
            ResetLights();
#endif
        }

        /// <summary>Reveals the current scene and resets the cabinet lights once the motion has settled.</summary>
        /// <returns>The lifetime of the current opening motion.</returns>
        internal async Task FadeOutAsync()
        {
            await _motion.PlayAsync(false);
#if GODOT_PC
            if (!_motion.IsClosing)
            {
                ResetLights();
            }
#endif
        }

#if GODOT_PC
        /// <summary>Applies the SceneSwitcher lights of a revealed scene.</summary>
        private static void ResetLights()
        {
            CabinetLed.SetAllLight(LedColor.white);
            CabinetLed.SetCabinetLight(1.0f);
        }
#endif

        /// <summary>Opens the curtain for a scene that was entered without the automatic reveal.</summary>
        /// <param name="scene">The scene that completed <see cref="Enter"/>.</param>
        /// <param name="frames">The frames the source controller renders before its reveal.</param>
        /// <returns>The opening motion, or a completed task when the scene has been left meanwhile.</returns>
        /// <remarks>Called while the scene starts, it opens the curtain even if the rest of the startup fails.</remarks>
        /// <exception cref="OperationCanceledException">The application is closing.</exception>
        internal async Task RevealAsync(Node scene, int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                await NextFrameAsync(_shutdown.Token);
            }
            if (_entered == scene && !_changing && !_quitting)
            {
                await FadeOutAsync();
            }
        }

        /// <summary>Forwards a native file drop to the shared archive and directory importer.</summary>
        /// <param name="paths">Absolute file and directory names delivered by the Godot window.</param>
        private void OnFilesDropped(string[] paths)
        {
            foreach (var path in paths)
            {
                var folder = FileSystem.Directory.Open(path);
                var archive = path.GetExtension().ToLowerInvariant() is "zip" or "adx";
                if (archive || folder.Exists)
                {
                    ChartImporter.AddImportTask(path);
                }
            }
        }

        /// <summary>Displays import progress on the persistent Unity loading canvas.</summary>
        /// <param name="message">The original progress text.</param>
        /// <param name="color">Optional text tint for a failed scan.</param>
        internal void SetLoadingText(string message, Color? color = null)
        {
            var label = _transition.GetNode<Label>("Main_Display/Text (TMP)");
            label.Text = message;
            label.SelfModulate = color ?? Colors.White;
        }

        /// <summary>Waits for the requested scene to be installed, including pending recording work.</summary>
        /// <param name="name">Source scene name.</param>
        /// <param name="autoFadeOut">Whether SceneSwitcher initiates the reveal after its post-load delay.</param>
        /// <returns>The active navigation operation.</returns>
        internal Task SwitchSceneAsync(string name, bool autoFadeOut = true)
        {
            SwitchScene(name, autoFadeOut);
            return _navigation;
        }

        /// <summary>Adapts the scene switch entry point of the original scene managers.</summary>
        /// <param name="name">Source scene name.</param>
        /// <param name="autoFadeOut">Whether SceneSwitcher initiates the reveal after its post-load delay.</param>
        internal void SwitchScene(string name, bool autoFadeOut = true)
        {
            Switch(Enum.Parse<MajScenes>(name), autoFadeOut);
        }

        /// <summary>Closes the outgoing scene once, including when a second control is pressed during a transition.</summary>
        /// <param name="next">Destination selected by the scene controller.</param>
        /// <param name="autoFadeOut">Whether to reveal a scene which has no loading controller.</param>
        internal void Switch(MajScenes next, bool autoFadeOut = true)
        {
            if (_changing)
            {
                return;
            }
            _changing = true;
            _navigation = NavigateAsync(next, autoFadeOut);
        }

        /// <summary>Applies the source scene switch order while Godot owns node removal and instantiation.</summary>
        /// <param name="next">Scene to load once the canvas is covered.</param>
        /// <param name="autoFadeOut">Whether to start the automatic post-load opening motion.</param>
        /// <returns>The pending navigation, observed by the application loop and shared importer.</returns>
        /// <exception cref="InvalidOperationException">The destination could not be loaded or did not start.</exception>
        /// <exception cref="OperationCanceledException">The application is closing.</exception>
        private async Task NavigateAsync(MajScenes next, bool autoFadeOut)
        {
            InputManager.ClearAllSubscriber();
            if (_scene is MajScenes.List or MajScenes.Setting or MajScenes.SortFind or MajScenes.Practice)
            {
                Save();
            }
            await FadeInAsync();
            if (_quitting)
            {
                return;
            }
            if (_scene == MajScenes.Empty && next == MajScenes.List)
            {
                RestoreCatalog();
            }
            var previous = GetTree().CurrentScene;
            var leavesGame = _scene == MajScenes.Game && next == MajScenes.Practice;
            var mustFinish = leavesGame || next is MajScenes.List or MajScenes.Game;
            if (mustFinish && BeginRecordingSave())
            {
                _afterSave = next;
            }
            else
            {
                ChangeScene(next);
            }
            while (_changing && !_quitting)
            {
                await NextFrameAsync(_shutdown.Token);
                var current = GetTree().CurrentScene;
                if (_changing && current != null && current != previous && current != _entered && current.IsNodeReady())
                {
                    throw new InvalidOperationException($"{next} did not start.");
                }
            }
            // Without an automatic reveal, the manager of the next scene calls FadeOut once its content is ready.
            if (_quitting || _scene != next || !autoFadeOut)
            {
                return;
            }
            await SceneTiming.Delay(_motion.RevealDelay);
            if (!_changing && !_quitting && _scene == next)
            {
                FadeOut();
            }
        }

        /// <summary>Preserves the current take through results and drains it before replay or navigation.</summary>
        /// <returns>True when the next frame must poll the shared recorder task.</returns>
        private bool BeginRecordingSave()
        {
            if (_recordingSave != null)
            {
                return true;
            }
            if (!Recorder.IsSaving && !Recorder.IsRecording)
            {
                return false;
            }
            _recordingSave = MajEnv.SystemSettings.Common.RecordMode == Settings.RecordModeOption.OBSTrigger
                ? Recorder.StopRecordAsync()
                : Recorder.FinishBeforeNavigationAsync();
            _ = _motion.PlayAsync(true);
            SetLoadingText(Text("MAJTEXT_SAVING_RECORDING"));
            return true;
        }

        /// <summary>Installs the selected Unity scene conversion after its source services have stopped.</summary>
        /// <param name="next">The requested destination.</param>
        /// <remarks>A destination that cannot be loaded leaves the current scene in place and reopens the curtain.</remarks>
        private void ChangeScene(MajScenes next)
        {
            var path = next switch
            {
                MajScenes.View => "unused/View",
                MajScenes.SlideTest => "Tests/SlideTest",
                _ => next.ToString()
            };
            var error = GetTree().ChangeSceneToFile($"res://Scenes/{path}.tscn");
            if (error != Error.Ok)
            {
                _changing = false;
                GD.PushError($"[Scene] Could not load {next} ({error}).");
                _ = FadeOutAsync();
            }
        }

        /// <summary>Observes a host operation after the input loop has moved to a new selection.</summary>
        /// <param name="operation">The selection-owned operation.</param>
        /// <param name="token">Cancellation associated with its selection.</param>
        internal static void ObserveSelection(Task operation, CancellationToken token)
        {
            _ = operation.ContinueWith(task =>
            {
                var error = task.Exception!.GetBaseException();
                if (!token.IsCancellationRequested)
                {
                    Diagnostics.MajDebug.LogWarning(nameof(ListManager), $"Selection request failed ({error.GetType().Name}).");
                }
            }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }

        /// <summary>Observes the lifetime of a selection request on the main thread.</summary>
        /// <param name="operation">The pending request.</param>
        /// <param name="token">Cancellation of the source selection.</param>
        /// <param name="taskName">Original task label or the host call site when the source had none.</param>
        internal void TrackSelectionTask(Task operation, CancellationToken token, [CallerMemberName] string taskName = "")
        {
            ListManager.AllBackgroundTasks.RemoveAll(static pending => pending.IsCompleted);
            ListManager.AllBackgroundTasks.Add(operation.Register(taskName));
            ObserveSelection(operation, token);
        }

        /// <summary>Restores the original selection after title initialization or a manual library refresh.</summary>
        internal void RestoreCatalog()
        {
            var selection = MajEnv.RuntimeConfig.List;
            if (selection.SelectedDirGuid == Guid.Empty)
            {
                var all = Array.Find(SongStorage.Collections, item => item.IsVirtual && item.Name == "All");
                if (all != null)
                {
                    selection.SelectedDirGuid = all.Id;
                }
            }
            Catalog = new CollectionListManager();
            Catalog.Init();
        }

        /// <summary>Reads a translation from the original MajdataPlay language resources.</summary>
        /// <param name="key">The text identifier.</param>
        /// <returns>The localized text or the untranslated key.</returns>
        internal string Text(string key)
        {
            return key.i18n();
        }

        /// <summary>Loads an existing sprite or jacket via the same storage backend as the chart.</summary>
        /// <param name="path">The image location.</param>
        /// <returns>The decoded texture, or null for missing or unreadable art.</returns>
        internal static Texture2D? Texture(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            var file = FileSystem.File.Open(path);
            if (!file.Exists)
            {
                return null;
            }
            return Texture(file.ReadAllBytes());
        }

        /// <summary>Loads an image buffer on the rendering thread.</summary>
        /// <param name="bytes">Encoded source data.</param>
        /// <returns>The loaded texture or null for an unsupported format.</returns>
        internal static Texture2D? Texture(ReadOnlySpan<byte> bytes)
        {
            using var image = Decode(bytes);
            return image == null ? null : ImageTexture.CreateFromImage(image);
        }

        /// <summary>Decodes an image on any thread.</summary>
        /// <param name="bytes">Encoded source data.</param>
        /// <returns>The pixels, or null for an unsupported format. The caller disposes them.</returns>
        private static Image? Decode(ReadOnlySpan<byte> bytes)
        {
            var image = new Image();
            // Several shipped bg.jpg files contain PNG data.
            var png = bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47 });
            var error = png ? image.LoadPngFromBuffer(bytes) : image.LoadJpgFromBuffer(bytes);
            if (error == Error.Ok)
            {
                return image;
            }
            image.Dispose();
            return null;
        }

        /// <summary>Uses the original object store and bounded sprite cache for every visible cover.</summary>
        /// <param name="song">Source song selected by this pooled slot.</param>
        /// <param name="delay">Delay before requesting an uncached cover, in milliseconds.</param>
        /// <param name="token">Cancelled when the source slot is rebound or released.</param>
        /// <returns>The shared texture, or null if the chart has no readable cover.</returns>
        /// <exception cref="OperationCanceledException">The selection changed before delivery.</exception>
        internal async Task<Texture2D?> LoadCoverAsync(ISongDetail song, int delay, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var cached = CachedCover(song);
            if (cached != null)
            {
                return cached;
            }
            await Task.Delay(delay, token);
            if (song is OnlineSongDetail online)
            {
                await online.GetCoverPathAsync(false, null, token);
            }
            return await ReadCoverAsync(song, token);
        }

        /// <summary>Gets the cover already stored for a song, decoding it once for every waiting control.</summary>
        /// <param name="song">The song whose files are available locally.</param>
        /// <param name="token">Cancels this caller's wait without affecting other controls.</param>
        /// <returns>The shared texture, or null if the chart has no readable cover.</returns>
        /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
        internal async Task<Texture2D?> ReadCoverAsync(ISongDetail song, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var path = song.CoverPath;
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            if (Cache.Sprite.TryGetValue(path, out var cached))
            {
                return cached;
            }
            if (!_pendingCovers.TryGetValue(path, out var pending))
            {
                pending = ReadCoverAsync(path);
                if (!pending.IsCompleted)
                {
                    _pendingCovers.Add(path, pending);
                }
            }
            return await pending.WaitAsync(token);
        }

        /// <summary>Shows a stored cover as soon as it has been decoded.</summary>
        /// <param name="song">The song whose files are available locally.</param>
        /// <param name="target">The control receiving the cover while its scene is loaded.</param>
        /// <returns>An operation that completes after the control was updated or its scene was left.</returns>
        internal async Task ShowCoverAsync(ISongDetail song, TextureRect target)
        {
            target.Texture = CachedCover(song);
            if (target.Texture != null)
            {
                return;
            }
            var cover = await ReadCoverAsync(song, CancellationToken.None);
            if (IsInstanceValid(target))
            {
                target.Texture = cover;
            }
        }

        /// <summary>Gets the cover of a song while the bounded sprite cache still holds it.</summary>
        /// <param name="song">The song displayed by the control.</param>
        /// <returns>The shared texture, or null when the cover has to be loaded or the song has none.</returns>
        internal static Texture2D? CachedCover(ISongDetail song)
        {
            var path = song.CoverPath;
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            return Cache.Sprite.TryGetValue(path, out var cached) ? cached : null;
        }

        /// <summary>Reads and decodes a cover on the thread pool, then stores its texture on the main thread.</summary>
        /// <param name="path">The cover file, which is also its key in the sprite cache.</param>
        /// <returns>The cached texture, or null when the file is missing or unreadable.</returns>
        private async Task<Texture2D?> ReadCoverAsync(string path)
        {
            try
            {
                using var image = await Task.Run(() =>
                {
                    var file = FileSystem.File.Open(path);
                    return file.Exists ? Decode(file.ReadAllBytes()) : null;
                });
                if (image == null)
                {
                    return null;
                }
                var texture = ImageTexture.CreateFromImage(image);
                Cache.Sprite.Set(path, texture);
                return texture;
            }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
            {
                Diagnostics.MajDebug.LogWarning(nameof(CoverSlot), $"Could not read a cover ({error.GetType().Name}).");
                return null;
            }
            finally
            {
                _pendingCovers.Remove(path);
            }
        }

        /// <summary>Adapts GameUpdater's lazy touch-radius drawing to Godot's canvas lifetime.</summary>
        private void UpdateTouchRadii()
        {
            var samples = TouchRadiusFrame.Samples;
            if (samples.IsEmpty)
            {
                _touchRadiusOverlay?.Hide();
                return;
            }
            if (_touchRadiusOverlay == null)
            {
                _touchRadiusOverlay = new TouchRadiusOverlay(this);
                _touchRadiusOverlay.Place(_sensorRoot.Transform);
            }
            _touchRadiusOverlay.Draw(samples);
        }

        /// <summary>Feeds the original control state machines before the scene handles this frame.</summary>
        /// <param name="delta">The elapsed time in seconds.</param>
        public override void _Process(double delta)
        {
#if GODOT_PC
            if (_initialized && !_quitting)
            {
                Rendering.VulkanLowLatencyVSync.OnFrameStart();
            }
#endif
            if (_stoppingTitle is { } pending)
            {
                if (pending.IsCompleted)
                {
                    _stoppingTitle = null;
                    if (pending.Exception is { } failure)
                    {
                        Diagnostics.MajDebug.LogException(nameof(TitleScene), failure.GetBaseException());
                    }
                    CompleteQuit();
                }
                return;
            }
            FrameInputTicks = MajTimeline.OnPreUpdate();
            if (LibraryTransition.Exception is { } error)
            {
                LibraryTransition = Task.CompletedTask;
                Diagnostics.MajDebug.LogException(nameof(ListManager), error.GetBaseException());
                if (_scene == MajScenes.Empty && !_changing && !_quitting)
                {
                    Switch(MajScenes.Login);
                }
            }
            _viewHost?.Poll(delta);
            if (_navigation.Exception is { } navigationError && !_quitting)
            {
                _navigation = Task.CompletedTask;
                _changing = false;
                GD.PushError($"[Scene] Navigation failed. {navigationError.GetBaseException().Message}");
                _ = FadeOutAsync();
            }
            if (_recordingSave is { IsCompleted: true } recording)
            {
                _recordingSave = null;
                SetLoadingText(string.Empty);
                if (recording.Exception != null || Recorder.LastSaveFailed)
                {
                    GD.PushWarning(Text("MAJTEXT_RECORDING_SAVE_FAILED"));
                }
                if (_quitting)
                {
                    UnloadForQuit();
                }
                else
                {
                    ChangeScene(_afterSave);
                }
                return;
            }
            if (_initialized && !_quitting)
            {
#if GODOT_ANDROID
                Platform.Android.AndroidDisplay.Sample();
                Rendering.MajAndroidDisplayResolution.Tick();
#endif
                RefreshTarget(false);
                if (!_changing && _scene != MajScenes.View && _canvas != null)
                {
                    RefreshLayout(false);
                }
                var beforeInput = _scene;
                InputManager.OnPreUpdate();
                InputCutoffTicks = InputClock.Now;
                if (!_changing && beforeInput == _scene && _scene != MajScenes.Game)
                {
                    UiInputRouter.Dispatch(InputManager.CurrentUiFrame);
                }
                _updater.TickHeartbeat();
                _runtimeInfo?.LateUpdate();
                NoteEffects?.Update();
                _sensors.Update();
                UpdateTouchRadii();
                Recorder.OnLateUpdate();
                if (!_changing && _scene != MajScenes.Init)
                {
#if GODOT_IOS
                    Platform.IOS.ChartInbox.Poll(delta);
#endif
                    ChartImporter.OnUpdate();
                }
#if GODOT_PC
                CabinetLed.OnLateUpdate();
                _dummyLedRenderer.OnLateUpdate();
#endif
                SceneControls.UpdateControls((float)delta);
                UiInputFrameClock.OnLateUpdate();
            }
        }

        /// <summary>Translates hardware and pointer events into the cabinet's coordinate space.</summary>
        /// <param name="input">An input event dispatched by Godot.</param>
        public override void _Input(InputEvent input)
        {
            if (_changing || input.Device == InputEvent.DeviceIdEmulation)
            {
                return;
            }
            switch (input)
            {
#if GODOT_ANDROID || GODOT_IOS
                case InputEventJoypadButton button:
                    Controls.Joypad(button);
                    break;
#endif
                case InputEventKey key:
                    Controls.KeyEvent(key);
                    break;
                case InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse:
                    Pointer(-1, mouse.Position, mouse.Pressed);
                    break;
                case InputEventMouseMotion motion when motion.ButtonMask.HasFlag(MouseButtonMask.Left):
                    Pointer(-1, motion.Position, true);
                    break;
                case InputEventScreenTouch touch:
                    Pointer(touch.Index, touch.Position, touch.Pressed);
                    break;
                case InputEventScreenDrag drag:
                    Pointer(drag.Index, drag.Position, true);
                    break;
            }
        }

        /// <summary>Maps a pointer to the original mesh coordinates and reverses the screen Y axis.</summary>
        /// <param name="id">The active pointer.</param>
        /// <param name="position">The viewport position.</param>
        /// <param name="pressed">Whether the contact is still active.</param>
        private void Pointer(int id, Vector2 position, bool pressed)
        {
            var offset = position - Display.GetCenter();
            var world = new Vector2(offset.X, -offset.Y) / PixelsPerUnit;
            Controls.Pointer(id, pressed ? world : null);
        }

        /// <summary>Stops the active scene and mixer before shutting down the rendering engine.</summary>
        /// <param name="exitCode">Exit status returned to the host or validation runner.</param>
        public void RequestQuit(int exitCode)
        {
            if (_quitting)
            {
                return;
            }
            _quitting = true;
            _changing = true;
            _exitCode = exitCode;
            var isSaving = false;
            if (_initialized)
            {
                RunStep(nameof(Recorder), () => isSaving = BeginRecordingSave());
            }
            if (!isSaving)
            {
                UnloadForQuit();
            }
        }

        /// <summary>Cancel discovery on scene removal and let outstanding database work resume on the engine loop.</summary>
        private void UnloadForQuit()
        {
            var tree = GetTree();
            var initialization = (tree.CurrentScene as TitleScene)?.Initialization;
            tree.UnloadCurrentScene();
            if (initialization is { IsCompleted: false })
            {
                _stoppingTitle = initialization.WaitAsync(TimeSpan.FromMilliseconds(MajDatabase.ShutdownTimeoutMs));
                return;
            }
            CompleteQuit();
        }

        /// <summary>Saves the profile and stops every initialized application service, whatever fails on the way.</summary>
        private void StopServices()
        {
            if (!_initialized)
            {
                return;
            }
            Save();
            RunStep(nameof(UserSettingSync), UserSettingSync.FlushOnQuit);
            GameManager.PublishQuit();
            RunStep(nameof(Recorder), Recorder.Shutdown);
            RunStep(nameof(Cache), Cache.AudioSample.Clear);
            RunStep(nameof(AudioManager), MajInstances.AudioManager.Dispose);
        }

        /// <summary>Releases the editor transport when it was opened.</summary>
        private void DisposeViewHost()
        {
            _viewHost?.Dispose();
            _viewHost = null;
        }

        /// <summary>Stops application services after outstanding captures have left the encoder, then always quits the engine.</summary>
        private void CompleteQuit()
        {
            var tree = GetTree();
            StopServices();
            RunStep(nameof(ViewHost), DisposeViewHost);
            RunStep(nameof(PlayerSession), _shutdown.Cancel);
            _background?.Stop();
            // Godot retires stopped playback objects on an audio mix following the stop request.
            var drain = Math.Max(0.1, AudioServer.GetOutputLatency() + 2 * AudioServer.GetTimeToNextMix());
            tree.CreateTimer(drain).Timeout += () => tree.Quit(_exitCode);
        }

#if GODOT_ANDROID
        /// <summary>Remembers whether this session suspended presentation while Android owns the surface.</summary>
        private bool _suspendedRendering;
#endif

        /// <summary>Handles window close and discards held keys on focus loss.</summary>
        /// <param name="what">The lifecycle notification from Godot.</param>
        public override void _Notification(int what)
        {
            if (what == NotificationWMCloseRequest)
            {
                RequestQuit(0);
            }
            else if (what == NotificationApplicationFocusOut)
            {
                UiInputRouter.CancelActive();
                Controls.Reset();
            }
            if (_initialized && !_quitting)
            {
                ForwardLifecycle(what);
            }
#if GODOT_ANDROID
            if (what == NotificationApplicationPaused && RenderingServer.RenderLoopEnabled)
            {
                // Android may release the Vulkan surface while the document picker owns the screen.
                _suspendedRendering = true;
                RenderingServer.RenderLoopEnabled = false;
            }
            else if (what == NotificationApplicationResumed && _suspendedRendering)
            {
                Rendering.MajAndroidDisplayResolution.RequestRefresh();
                RenderingServer.RenderLoopEnabled = true;
                _suspendedRendering = false;
            }
#endif
        }

        /// <summary>Applies GameManager's focus and pause handling, which saves the profile before a mobile system may end the process.</summary>
        /// <param name="what">The lifecycle notification from Godot.</param>
        private void ForwardLifecycle(int what)
        {
            var isPaused = what == NotificationApplicationPaused;
#if GODOT_ANDROID
            if (what == NotificationApplicationFocusIn)
            {
                // PowerKeeper may reload its per-game refresh policy while the player is in the background.
                GameManager.SetFrameRate(MajEnv.SystemSettings.Rendering.FPSLimit);
            }
            if (isPaused && Recorder.IsRecording)
            {
                RunStep(nameof(Recorder), Recorder.StopRecord);
            }
#endif
            if (isPaused || what == NotificationApplicationResumed)
            {
                RunStep(nameof(GameManager), () => GameManager.PublishPause(isPaused));
            }
            var isSuspending = isPaused || what == NotificationApplicationFocusOut;
            if (_mobileResources && isSuspending)
            {
                Save();
            }
        }

        /// <summary>Commits the current selection and the original settings documents.</summary>
        internal void Save()
        {
            try
            {
                if (Catalog != null)
                {
                    MajEnv.RuntimeConfig.List.SelectedDirGuid = Songs.Id;
                    if (!Songs.IsEmpty)
                    {
                        MajEnv.RuntimeConfig.List.SelectedSongId = Song.Id;
                    }
                }
                MajEnv.SaveHostSettings();
            }
            catch (Exception error)
            {
                GD.PushError($"[Settings] Save failed. {error.Message}");
            }
        }

        /// <summary>Releases chart caches when the player closes.</summary>
        public override void _ExitTree()
        {
            DisposeViewHost();
            Majdata<GameInfo>.Free();
            PanelOptics.Release();
            _updater.Dispose();
            _runtimeInfo?.Dispose();
            GetWindow().FilesDropped -= OnFilesDropped;
#if GODOT_ANDROID || GODOT_IOS
            Input.JoyConnectionChanged -= Controls.OnJoyConnectionChanged;
#endif
#if GODOT_ANDROID
            Rendering.MajAndroidDisplayResolution.Restore();
            Platform.Android.AndroidRuntime.Shutdown();
#endif
#if GODOT_PC
            Rendering.VulkanLowLatencyVSync.Shutdown();
#endif
            GameDeviceManager.Shutdown();
            ScreenTouchMapper.Dispose();
            if (_initialized)
            {
                if (!_quitting)
                {
                    StopServices();
                }
                Majdata<AudioManager>.Free();
                var skins = MajInstances.SkinManager;
                skins.OnSkinChanged -= OnSkinChanged;
                if (skins.IsInited)
                {
                    skins.SelectedSkin.UnloadAsync().GetAwaiter().GetResult();
                }
                Majdata<SkinManager>.Free();
            }
            _shutdown.Cancel();
            foreach (var collection in SongStorage.Collections)
            {
                foreach (var song in collection.GetOriginSnapshot())
                {
                    (song as IDisposable)?.Dispose();
                }
            }
            MajEnv.Online.Dispose();
            MajEnv.SharedHttpClient.Dispose();
            if (!_initialized)
            {
                // A partially initialized host may own a database without having published the quit event.
                MajDatabase.CloseAllAsync().GetAwaiter().GetResult();
            }
            _shutdown.Dispose();
            Cache.Sprite.Clear();
            Cache.Texture.Clear();
            Cache.MaidataRadar.Clear();
            Cache.MaidataAnalyze.Clear();
            _theme.Dispose();
            Diagnostics.MajDebug.Shutdown();
#if TOOLS
            TaskTracker.ClearCompleted();
            TaskTracker.ReadActiveScene = null;
#endif
            Instance = null!;
        }
    }
}
