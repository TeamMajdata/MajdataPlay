#nullable enable
using Godot;
using MajdataPlay.Scenes.SortFind;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Hosts the source search controller and the native input field in the exported scene.</summary>
    public sealed partial class SortFindScene : Node
    {
        /// <summary>Current pending search and sort interaction.</summary>
        private SortFindManager? _manager;

        /// <summary>Registers this scene before focusing its editor.</summary>
        public override void _Ready()
        {
            PlayerSession.Instance.Enter(this);
            _manager = new SortFindManager(this);
        }

        /// <summary>Detaches the current input handler and editor submission.</summary>
        public override void _ExitTree()
        {
            _manager?.Dispose();
        }
    }
}
