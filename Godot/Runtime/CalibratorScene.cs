#nullable enable
using Godot;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Calibrator;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Connects the original audio calibrator to the exported labels, buttons and Godot mixer.</summary>
    public sealed partial class CalibratorScene : Node
    {
        /// <summary>Calibration state and timing owned by the shared controller.</summary>
        private CalibratorManager _controller = null!;

        /// <summary>Attaches the original sample and calibration display.</summary>
        public override void _Ready()
        {
            PlayerSession.Instance.Enter(this);
            _controller = new CalibratorManager(GetNode<Control>("CanvasTemplate/Main_Display"));
            UiInputRouter.Register(_controller, this);
        }

        /// <summary>Updates the calibration display after the shared input dispatch.</summary>
        /// <param name="delta">Time since the preceding frame.</param>
        public override void _Process(double delta)
        {
            _controller.Update();
        }

        /// <summary>Releases the original sample and input state when leaving calibration.</summary>
        public override void _ExitTree()
        {
            if (_controller != null)
            {
                UiInputRouter.Unregister(_controller);
                _controller.Dispose();
            }
        }
    }
}
