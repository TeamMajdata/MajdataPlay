#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Aligns native UI callbacks before, during and after sampling with the same navigation frame.</summary>
    internal static class UiInputFrameClock
    {
        /// <summary>The current update's timeline frame once its clock has advanced.</summary>
        private static ulong? s_navigationFrame;

        /// <summary>Marks the timeline advance before the input system can invoke synchronous callbacks.</summary>
        internal static void OnSamplingStarted()
        {
            s_navigationFrame = MajTimeline.FrameCount;
        }

        /// <summary>Records a completed update, including frames published directly by the test simulator.</summary>
        /// <param name="frame">The publication identifying this update.</param>
        internal static void OnInputFramePublished(in UiInputFrame frame)
        {
            s_navigationFrame = frame.IsValid ? frame.Frame : null;
        }

        /// <summary>Associates subsequent callbacks with the upcoming update.</summary>
        internal static void OnLateUpdate()
        {
            s_navigationFrame = null;
        }

        /// <summary>Forgets the previous scene's update.</summary>
        internal static void OnSceneReset()
        {
            s_navigationFrame = null;
        }

        /// <summary>Resolves the navigation slot of an input or Unity UI callback.</summary>
        /// <returns>The current timeline frame, or the upcoming frame before the timeline advances.</returns>
        internal static ulong GetNavigationFrame()
        {
            return s_navigationFrame ?? (MajTimeline.FrameCount + 1);
        }
    }
}
