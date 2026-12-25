#nullable enable
using Godot;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Title;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Connects title feedback and the start gesture to the local song scan.</summary>
    public sealed partial class TitleScene : Node
    {
        /// <summary>Original initialization and release handling for this scene.</summary>
        private TitleManager _manager = null!;

        /// <summary>The original title message panel.</summary>
        private const string Panel = "CanvasTemplate/Main_Display/Title echo bg";

        /// <summary>Cancels pending storage work on shutdown.</summary>
        private readonly CancellationTokenSource _lifetime = new();

        /// <summary>The current scan, observed on completion by the frame loop.</summary>
        internal Task Initialization { get; private set; } = Task.CompletedTask;

        /// <summary>Whether the library can be entered.</summary>
        private bool _ready;

        /// <summary>Begins chart discovery after the title nodes enter the tree.</summary>
        public override void _Ready()
        {
            var session = PlayerSession.Instance;
            session.Enter(this);
            MajInstances.AudioManager.PlaySFX("bgm_title.mp3");
            _manager = new TitleManager(GetNode<Label>(Panel + "/Echo"));
            UiInputRouter.Register(_manager, this);
            TitleManager.PlayEntrance(GetNode<Control>("CanvasTemplate/Main_Display"));
            Initialization = _manager.InitializeAsync(_lifetime.Token);
        }

        /// <summary>Updates the original scan indicator and observes the scan result.</summary>
        /// <param name="delta">The elapsed time used by the three-second loading rotation.</param>
        public override void _Process(double delta)
        {
            if (_ready)
            {
                return;
            }
            var indicator = GetNode<Control>(Panel + "/LoadingPrefab");
            if (!Initialization.IsCompleted)
            {
                return;
            }
            indicator.Hide();
            var session = PlayerSession.Instance;
            if (Initialization.Exception != null)
            {
                GD.PushError($"[Title] {Initialization.Exception.GetBaseException().Message}");
            }
            _ready = Initialization.IsCompletedSuccessfully;
            var text = _ready ? "MAJTEXT_PRESS_ANY_KEY" : "MAJTEXT_ERR_SCAN_CHARTS_FAILED";
            GetNode<Label>(Panel + "/Echo").Text = session.Text(text);
            GD.Print($"[Title] {SongStorage.TotalChartCount} songs in {SongStorage.Collections.Length} collections");
            SetProcess(false);
        }

        /// <summary>Accepts a released key or pointer once the songs are available.</summary>
        /// <param name="input">The title gesture.</param>
        public override void _UnhandledInput(InputEvent input)
        {
            if (!_ready)
            {
                return;
            }
            if (input is InputEventKey { Pressed: false, Echo: false } released)
            {
                var code = released.PhysicalKeycode != Key.None ? released.PhysicalKeycode : released.Keycode;
                if (code == KeyboardHelper.ToUnityKeyCode(KeyboardHelper.GetBindingKey(ButtonZone.Test)))
                {
                    _manager.Release(true);
                    return;
                }
            }
            var key = input is InputEventKey { Pressed: false, Echo: false };
            var mouse = input is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left };
            var touch = input is InputEventScreenTouch { Pressed: false };
            var gamepad = input is InputEventJoypadButton { Pressed: false };
            if (key || mouse || touch || gamepad)
            {
                _manager.Release(false);
            }
        }

        /// <summary>Stops discovery when leaving the title scene.</summary>
        public override void _ExitTree()
        {
            if (_manager != null)
            {
                UiInputRouter.Unregister(_manager);
            }
            MajInstances.AudioManager.StopSFX("bgm_title.mp3");
            _lifetime.Cancel();
            _lifetime.Dispose();
        }
    }
}
