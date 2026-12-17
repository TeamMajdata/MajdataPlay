#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Stack-bound input shared by the handlers of a single menu dispatch.</summary>
    internal ref struct UiInputContext
    {
        /// <summary>Creates a context for one published frame.</summary>
        /// <param name="frame">The published control snapshot.</param>
        internal UiInputContext(in UiInputFrame frame)
        {
            Frame = frame;
        }

        /// <summary>Gets the control snapshot for this dispatch.</summary>
        internal UiInputFrame Frame { get; }
    }
}
