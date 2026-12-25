#nullable enable
using Godot;
using MajdataPlay.Import;
using System.Threading.Tasks;
using MajdataPlay.Scenes.Test;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Transfers the cabinet and camera from Init to the persistent Godot session.</summary>
    public sealed partial class InitScene : Node
    {
        /// <summary>Tracks the one-second transition delay in GameManager.StartInternal.</summary>
        private double _remaining = 1;

        /// <summary>Startup archive imports that must finish before the initial catalog scan.</summary>
        private Task? _imports;

        /// <summary>Reads the resolved Unity input layout and clears editor-only status text.</summary>
        public override void _Ready()
        {
            SetProcess(false);
            var session = PlayerSession.Instance;
            session.InitializeCabinet(this);
            session.Enter(this);
            SetProcess(true);
            GetNode<Label>("GlobalCanvas/Sub_Display/RuntimeInfoDisplayer").Hide();
            GetNode<Label>("GlobalCanvas/Main_Display/Text (TMP)").Text = string.Empty;
        }

        /// <summary>Enters the title scene after initialization.</summary>
        /// <param name="delta">The elapsed seconds.</param>
        public override void _Process(double delta)
        {
            var loading = PlayerSession.Instance.LoadingSkin;
            if (!loading.IsCompleted)
            {
                return;
            }
            if (loading.Exception is { } failure)
            {
                // Later scenes only wait for the startup to end, so an unfinished service must not hold the player here.
                Diagnostics.MajDebug.LogException(nameof(InitScene), failure.GetBaseException());
            }
            _remaining -= delta;
            if (_remaining <= 0)
            {
                var session = PlayerSession.Instance;
                if (_imports == null)
                {
                    session.RetainBackground(GetNode<Control>("Canvas_Background"));
#if GODOT_IOS
                    Platform.IOS.ChartInbox.Drain();
#endif
                    _imports = ChartImporter.OnStartAsync().AsTask();
                }
                if (!_imports.IsCompleted)
                {
                    return;
                }
                SetProcess(false);
                if (_imports.Exception is { } importError)
                {
                    Diagnostics.MajDebug.LogException(importError.GetBaseException());
                }
                switch (MajEnv.Mode)
                {
#if TOOLS
                    case RunningMode.View when GameManager.IsSlideTest:
                        session.Switch(MajScenes.SlideTest);
                        break;
#endif
                    case RunningMode.View:
                        GameManager.ApplyProcessPriority();
                        session.Switch(MajScenes.View);
                        break;
                    case RunningMode.Test:
                        GameManager.ApplyProcessPriority();
                        IOListener.NextScene = nameof(MajScenes.Title);
                        session.Switch(MajScenes.Test);
                        break;
                    default:
                        GameManager.ApplyProcessPriority();
                        session.Switch(MajScenes.Title);
                        break;
                }
            }
        }
    }
}
