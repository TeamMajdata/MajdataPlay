#nullable enable
using Godot;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Login;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Exposes the original guest route for a local session without an online endpoint.</summary>
    public sealed partial class LoginScene : Node, IUiInputRoot
    {
        /// <inheritdoc/>
        MajScenes IUiInputRoot.InputScene => MajScenes.Login;

        /// <inheritdoc/>
        void IUiInputHandler.CancelInput()
        {
            _actions.CancelAll();
            if (_login != null)
            {
                ((IUiInputHandler)_login).CancelInput();
            }
        }

        /// <summary>Retains the guest button and touch bindings of the login screen.</summary>
        private readonly LoginInputActions _actions = new();

        /// <summary>Original login state machine when one or more endpoints are enabled.</summary>
        private LoginManager? _login;

        /// <summary>Displays the available local login control in its converted panel.</summary>
        public override void _Ready()
        {
            var session = PlayerSession.Instance;
            session.Enter(this);
            var panel = GetNode<Control>("CanvasTemplate/Main_Display/Components");
            if (MajEnv.SystemSettings.Network.Online.Enable && MajEnv.ApiEndpoints.Length > 0)
            {
                _login = new LoginManager(this);
                panel.GetNode<LineEdit>("Username input/Text Area/Text (Legacy)").TextSubmitted += _ =>
                    panel.GetNode<LineEdit>("Password input/Text Area/Text (Legacy)").GrabFocus();
                panel.GetNode<LineEdit>("Password input/Text Area/Text (Legacy)").TextSubmitted += _ =>
                    _login.Submit(UiLoginCommandFlags.Submit);
                return;
            }
            foreach (var item in panel.GetChildren())
            {
                if (item is Control control)
                {
                    control.Visible = control.Name.ToString() is "Window" or "Ring" or "Title" or "Button5";
                }
            }
            panel.GetNode<Label>("Title").Text = panel.GetNode<Label>("Button5/Text (TMP)").Text;
            _ = session.RevealAsync(this, 0);
            var guest = panel.GetNode<Control>("Button5");
            SceneControls.Bind(guest, () =>
            {
                if (UiInputRouter.IsCurrentRoot(this))
                {
                    session.Switch(MajScenes.List, false);
                }
            });
        }

        /// <summary>Reads the physical guest confirmation from the shared UI context.</summary>
        /// <param name="context">The live publication from the original scene input router.</param>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            if (_login != null)
            {
                if (_login.Completion.Exception != null)
                {
                    GD.PushWarning($"[Login] {_login.Completion.Exception.GetBaseException().GetType().Name}");
                    PlayerSession.Instance.Switch(MajScenes.List, false);
                    return;
                }
                ((IUiInputHandler)_login).HandleInput(ref context);
                return;
            }
            if (context.TryConsume(_actions.Cancel, UiTrigger.ClickCompleted))
            {
                PlayerSession.Instance.Switch(MajScenes.List, false);
            }
        }

        /// <summary>Cancels pending login stages when navigation retires this scene.</summary>
        public override void _ExitTree()
        {
            UiInputRouter.Unregister(this);
            _login?.Dispose();
        }
    }
}
