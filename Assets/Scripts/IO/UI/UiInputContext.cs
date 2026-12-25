#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Stack-bound input shared by the handlers of a single scene dispatch.</summary>
    internal ref struct UiInputContext
    {
        /// <summary>Creates a context for one published frame.</summary>
        /// <param name="frame">The published control snapshot.</param>
        internal UiInputContext(UiInputFrame frame)
        {
            Frame = frame;
            Consumed = 0;
        }

        /// <summary>Gets the control snapshot for this dispatch.</summary>
        internal UiInputFrame Frame { get; }

        /// <summary>Gets the physical contacts already claimed by earlier handlers.</summary>
        internal ulong Consumed { get; private set; }

        /// <summary>Reads an action for observation without taking ownership.</summary>
        /// <param name="action">The logical binding.</param>
        /// <returns>Its unfiltered snapshot, including contacts consumed by other handlers.</returns>
        internal UiActionSnapshot Read(UiActionBinding action)
        {
            return action.Sample(Frame);
        }

        /// <summary>Claims all available sources of one trigger as one logical operation.</summary>
        /// <param name="action">The action to sample.</param>
        /// <param name="trigger">The signal to claim.</param>
        /// <returns>True if this handler acquired at least one new physical source.</returns>
        internal bool TryConsume(UiActionBinding action, UiTrigger trigger)
        {
            if (!Frame.IsValid)
            {
                return false;
            }
            var snapshot = Read(action);
            var signals = trigger switch
            {
                UiTrigger.Pressed when snapshot.PressedThisFrame => snapshot.PressedMask,
                UiTrigger.Held => snapshot.HeldMask,
                UiTrigger.Released when snapshot.ReleasedThisFrame => snapshot.ReleasedMask,
                UiTrigger.ClickCompleted => snapshot.ClickCompletedMask,
                UiTrigger.ReleaseCompleted => snapshot.ReleaseCompletedMask,
                _ => 0UL
            };
            var available = action.Claim(signals, Consumed);
            Consumed |= available;
            return available != 0;
        }

        /// <summary>Claims a complete raw chord without taking any of a partial or blocked combination.</summary>
        /// <param name="sources">The required physical button or sensor bits in cabinet order.</param>
        /// <returns>True if every requested contact was held and available to this handler.</returns>
        internal bool TryConsumeChord(ulong sources)
        {
            if (sources == 0 || (sources & Consumed) != 0 || (Frame.HeldSources & sources) != sources)
            {
                return false;
            }
            Consumed |= sources;
            return true;
        }

        /// <summary>Reserves all sources of a logical action without invoking its business command.</summary>
        /// <param name="action">The binding whose sources are unavailable to subsequent handlers.</param>
        internal void Block(UiActionBinding action)
        {
            BlockSources(action.GetPhysicalMask(ulong.MaxValue));
        }

        /// <summary>Applies a physical ownership mask to lower layers of the current dispatch.</summary>
        /// <param name="sources">Global button and touch bits.</param>
        internal void BlockSources(ulong sources)
        {
            Consumed |= sources;
        }
    }
}
