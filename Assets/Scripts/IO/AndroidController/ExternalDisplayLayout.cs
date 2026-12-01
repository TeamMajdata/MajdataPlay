#nullable enable
namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Tells the screen layout consumers whether an external display owns Unity's output. While it does, the game is
    /// shown on the unmodified cabinet canvas; the saved phone transform is kept and applies again on return. Without the
    /// Android USB controller feature the value is always false, so every consumer stays on its stock path.
    /// </summary>
    internal static class ExternalDisplayLayout
    {
        /// <summary>Gets whether an external display currently owns Unity's output.</summary>
        public static bool IsActive { get; private set; }

        /// <summary>Records which display owns Unity's output; only the Android controller runtime calls this.</summary>
        /// <param name="active">Whether an external display owns the output.</param>
        internal static void SetActive(bool active)
        {
            IsActive = active;
        }

        /// <summary>Gets whether the saved main-screen transform applies to the current output.</summary>
        /// <param name="configured">The saved <c>MainScreenTransform</c> setting.</param>
        /// <returns><paramref name="configured"/> while the phone owns the output; false on an external display.</returns>
        public static bool PhoneTransform(bool configured)
        {
            return configured && !IsActive;
        }
    }
}
