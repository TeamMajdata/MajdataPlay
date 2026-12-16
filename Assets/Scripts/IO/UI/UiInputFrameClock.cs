using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Identifies an input frame published by <see cref="InputManager"/> and the generation of its reset epoch.</summary>
    internal readonly struct UiInputFrame
    {
        /// <summary>Initializes a published input frame.</summary>
        /// <param name="frame">The timeline frame number at publication.</param>
        /// <param name="generation">The input reset generation at publication.</param>
        internal UiInputFrame(ulong frame, uint generation)
        {
            Frame = frame;
            Generation = generation;
            IsValid = true;
        }

        /// <summary>Gets the timeline frame number at publication.</summary>
        internal ulong Frame { get; }

        /// <summary>Gets the reset generation at publication.</summary>
        internal uint Generation { get; }

        /// <summary>Gets whether the frame was published by a completed input update.</summary>
        internal bool IsValid { get; }
    }

    /// <summary>
    /// Tracks whether the current update has published an input frame and provides the frame token used to deduplicate
    /// navigation actions that may run before or after the frame update in the same Unity frame.
    /// </summary>
    internal static class UiInputFrameClock
    {
        /// <summary>The most recently published input frame.</summary>
        private static UiInputFrame _current;

        /// <summary>Whether the current update has published its input frame.</summary>
        private static bool _isPublishedThisUpdate;

        /// <summary>Gets the most recently published input frame.</summary>
        internal static UiInputFrame Current => _current;

        /// <summary>Records a newly published input frame.</summary>
        /// <param name="frame">The frame that was published.</param>
        internal static void OnInputFramePublished(in UiInputFrame frame)
        {
            _current = frame;
            _isPublishedThisUpdate = frame.IsValid;
        }

        /// <summary>Clears the publication marker after the update callbacks of the current Unity frame finished.</summary>
        internal static void OnLateUpdate()
        {
            _isPublishedThisUpdate = false;
        }

        /// <summary>Clears the current frame when a scene reset invalidates it.</summary>
        internal static void OnSceneReset()
        {
            _current = default;
            _isPublishedThisUpdate = false;
        }

        /// <summary>
        /// Gets the timeline frame token of the current update. Before the input frame is published the token names the
        /// upcoming frame, so a UI callback that runs earlier in the same Unity frame matches the frame it precedes.
        /// </summary>
        /// <returns>The frame token used to deduplicate navigation actions.</returns>
        internal static ulong GetNavigationFrame()
        {
            if (_isPublishedThisUpdate)
            {
                return _current.Frame;
            }
            return MajTimeline.FrameCount + 1;
        }
    }
}
