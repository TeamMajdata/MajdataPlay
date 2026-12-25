#nullable enable
using Godot;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Title;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Hosts the original title manager and observes its local song scan.</summary>
    public sealed partial class TitleScene : Node
    {
        /// <summary>Original initialization and release handling for this scene.</summary>
        private TitleManager _manager = null!;

        /// <summary>Cancels pending storage work on shutdown.</summary>
        private readonly CancellationTokenSource _lifetime = new();

        /// <summary>The current scan, observed on completion by the frame loop.</summary>
        internal Task Initialization { get; private set; } = Task.CompletedTask;

        /// <summary>Gets the database work that must settle before the stores are closed.</summary>
        internal Task OpeningStore => _manager?.OpeningStore ?? Task.CompletedTask;

        /// <summary>Begins chart discovery after the title nodes enter the tree.</summary>
        public override void _Ready()
        {
            var session = PlayerSession.Instance;
            session.Enter(this);
            _manager = new TitleManager(GetNode<Control>("CanvasTemplate/Main_Display/Title echo bg"));
            UiInputRouter.Register(_manager, this);
            TitleManager.PlayEntrance(GetNode<Control>("CanvasTemplate/Main_Display"));
            Initialization = _manager.InitAsync(_lifetime.Token);
        }

        /// <summary>Reports the settled scan or a failure outside the original scan handling.</summary>
        /// <param name="delta">Time since the preceding frame.</param>
        public override void _Process(double delta)
        {
            if (!Initialization.IsCompleted)
            {
                return;
            }
            if (Initialization.Exception != null)
            {
                Diagnostics.MajDebug.LogException(nameof(TitleScene), Initialization.Exception.GetBaseException());
            }
            GD.Print($"[Title] {SongStorage.TotalChartCount} songs in {SongStorage.Collections.Length} collections");
            SetProcess(false);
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
