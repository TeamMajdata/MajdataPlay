#nullable enable
using Godot;
using MajdataPlay.Scenes.TotalResult;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Hosts the original course summary controller in the converted scene.</summary>
    public sealed partial class TotalResultScene : Node
    {
        /// <summary>Controller for the current course, including its stage cover requests.</summary>
        private TotalResultManager? _controller;

        /// <summary>Attaches a valid course and leaves an independently opened scene safely.</summary>
        public override void _Ready()
        {
            var session = PlayerSession.Instance;
            session.Enter(this);
            var round = session.Round;
            if (round?.DanInfo == null)
            {
                SetProcess(false);
                Callable.From(() => session.Switch(MajScenes.List)).CallDeferred();
                return;
            }
            _controller = new TotalResultManager(this, round);
        }

        /// <summary>Releases the controller before its original controls leave the tree.</summary>
        public override void _ExitTree()
        {
            _controller?.Dispose();
        }
    }
}
