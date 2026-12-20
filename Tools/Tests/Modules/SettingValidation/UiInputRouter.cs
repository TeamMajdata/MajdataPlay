#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Supplies the lifecycle boundary for a harness that dispatches to the manager directly.</summary>
    internal static class UiInputRouter
    {
        /// <summary>The harness has no Unity scenes to register against.</summary>
        /// <param name="root">The enabled setting manager.</param>
        internal static void Register(IUiInputRoot root)
        {
        }

        /// <summary>Cancels pending input on disable just as the scene router does.</summary>
        /// <param name="root">The disabled setting manager.</param>
        internal static void Unregister(IUiInputRoot root)
        {
            root.CancelInput();
        }
    }
}
