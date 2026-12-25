#nullable enable
using Godot;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Login;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Hosts the original login manager in the converted scene.</summary>
    public sealed partial class LoginScene : Node, IUiInputRoot
    {
        /// <inheritdoc/>
        MajScenes IUiInputRoot.InputScene => MajScenes.Login;

        /// <inheritdoc/>
        void IUiInputHandler.CancelInput()
        {
            if (_login != null)
            {
                ((IUiInputHandler)_login).CancelInput();
            }
        }

        /// <summary>Original login state machine, created once the scene is part of the tree.</summary>
        private LoginManager? _login;

        /// <summary>Starts the original login manager once the converted panel is in the tree.</summary>
        public override void _Ready()
        {
            PlayerSession.Instance.Enter(this);
            // The manager may leave at once, which the tree only allows after it finished adding this scene.
            Callable.From(() =>
            {
                _login = new LoginManager(this);
            }).CallDeferred();
        }

        /// <summary>Forwards the shared UI context to the original login manager.</summary>
        /// <param name="context">The live publication from the original scene input router.</param>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            if (_login == null)
            {
                return;
            }
            if (_login.Completion.Exception != null)
            {
                Diagnostics.MajDebug.LogWarning(nameof(LoginScene), _login.Completion.Exception.GetBaseException().GetType().Name);
                PlayerSession.Instance.Switch(MajScenes.List, false);
                return;
            }
            ((IUiInputHandler)_login).HandleInput(ref context);
        }

        /// <summary>Cancels pending login stages when navigation retires this scene.</summary>
        public override void _ExitTree()
        {
            UiInputRouter.Unregister(this);
            _login?.Dispose();
        }
    }
}
