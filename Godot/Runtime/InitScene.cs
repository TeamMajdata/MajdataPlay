#nullable enable
using Godot;
using MajdataPlay.Import;
using System.Threading.Tasks;
using MajdataPlay.Scenes.Test;
using MajdataPlay.Settings;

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
            GetNode<Label>("GlobalCanvas/Main_Display/Text (TMP)").Text = session.Text("MAJTEXT_SCANNING_CHARTS");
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
                GD.PushError($"[Init] Unable to load skin. {failure.GetBaseException().Message}");
                SetProcess(false);
                return;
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
                foreach (var argument in OS.GetCmdlineUserArgs())
                {
                    if (argument == "--view-mode")
                    {
                        MajEnv.Mode = RunningMode.View;
                        MajEnv.SystemSettings.Mod.AutoPlay = AutoplayModeOption.Enable;
                        session.Switch(MajScenes.View);
                        return;
                    }
                    if (argument == "--test-mode")
                    {
                        MajEnv.Mode = RunningMode.Test;
                        IOListener.NextScene = nameof(MajScenes.Title);
                        session.Switch(MajScenes.Test);
                        return;
                    }
                }
                session.Switch(MajScenes.Title);
            }
        }
    }
}
