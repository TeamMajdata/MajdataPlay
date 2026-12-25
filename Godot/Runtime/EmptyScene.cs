#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Hosts the source loading canvas while the initiating controller owns its background work.</summary>
    public sealed partial class EmptyScene : Node
    {
        /// <summary>Signals that the previous selection and its controls have left the tree.</summary>
        public override void _Ready()
        {
            PlayerSession.Instance.Enter(this);
        }
    }
}
