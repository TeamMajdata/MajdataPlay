#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Shares a single navigation slot between synchronous Unity callbacks and cabinet input.</summary>
    internal struct UiNavigationGate
    {
        /// <summary>Timeline frame last claimed.</summary>
        private ulong _frame;

        /// <summary>Scene reset generation of the last claim.</summary>
        private uint _generation;

        /// <summary>Claims navigation for the current or upcoming input frame.</summary>
        /// <returns>False when a callback or cabinet action already navigated this frame.</returns>
        internal bool TryClaim()
        {
            var frame = UiInputFrameClock.GetNavigationFrame();
            var generation = InputManager.UiInputGeneration;
            if (_generation == generation && _frame == frame)
            {
                return false;
            }
            _frame = frame;
            _generation = generation;
            return true;
        }
    }
}
