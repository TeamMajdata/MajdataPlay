#nullable enable
using Godot;
using MajdataPlay.Scenes.Test;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Connects IOListener to the original world-space label and collider projections.</summary>
    public sealed partial class TestScene : Node
    {
        /// <summary>Measures the original test-button hold and handles page switching.</summary>
        private IOListener _listener = null!;

        /// <summary>Applies the source font to all three text groups and binds the raw contacts.</summary>
        public override void _Ready()
        {
            PlayerSession.Instance.Enter(this);
            var objects = GetNode<Node2D>("Objects");
            var theme = GetNode<Control>("CanvasTemplate").Theme;
            foreach (var item in objects.FindChildren("*", nameof(Label), true, false))
            {
                if (item is Label label)
                {
                    label.Theme = theme;
                    new SceneText(label).Fit(label.Text);
                }
            }
            _listener = new IOListener(objects);
        }

        /// <summary>Dispatches each sensor or button sample using the shared state machine.</summary>
        /// <param name="delta">Time since the previous frame.</param>
        public override void _Process(double delta)
        {
            _listener.Update();
        }
    }
}
