using System;
using System.Runtime.CompilerServices;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>
    /// The immutable result of sampling one <see cref="UiActionBinding"/> for a published input frame.
    /// Per-source masks describe the sources that reported each signal in that frame.
    /// </summary>
    internal readonly struct UiActionSnapshot
    {
        /// <summary>Initializes a snapshot.</summary>
        /// <param name="isPressed">Whether the action is held.</param>
        /// <param name="pressedThisFrame">Whether the action was pressed this frame.</param>
        /// <param name="releasedThisFrame">Whether the action was released this frame.</param>
        /// <param name="clickCompletedThisFrame">Whether a delayed click completed this frame.</param>
        /// <param name="releaseCompletedThisFrame">Whether a delayed release completion occurred this frame.</param>
        /// <param name="releaseHeldDuration">The held duration of the released source, or zero.</param>
        /// <param name="heldMask">The per-source held mask.</param>
        /// <param name="pressedMask">The per-source pressed mask.</param>
        /// <param name="releasedMask">The per-source released mask.</param>
        /// <param name="clickCompletedMask">The per-source delayed click completion mask.</param>
        /// <param name="releaseCompletedMask">The per-source delayed release completion mask.</param>
        internal UiActionSnapshot(
            bool isPressed,
            bool pressedThisFrame,
            bool releasedThisFrame,
            bool clickCompletedThisFrame,
            bool releaseCompletedThisFrame,
            float releaseHeldDuration,
            ulong heldMask,
            ulong pressedMask,
            ulong releasedMask,
            ulong clickCompletedMask,
            ulong releaseCompletedMask)
        {
            IsPressed = isPressed;
            PressedThisFrame = pressedThisFrame;
            ReleasedThisFrame = releasedThisFrame;
            ClickCompletedThisFrame = clickCompletedThisFrame;
            ReleaseCompletedThisFrame = releaseCompletedThisFrame;
            ReleaseHeldDuration = releaseHeldDuration;
            HeldMask = heldMask;
            PressedMask = pressedMask;
            ReleasedMask = releasedMask;
            ClickCompletedMask = clickCompletedMask;
            ReleaseCompletedMask = releaseCompletedMask;
        }

        /// <summary>Gets whether any source is held.</summary>
        internal bool IsPressed { get; }

        /// <summary>Gets whether the action reported a press edge for this frame.</summary>
        internal bool PressedThisFrame { get; }

        /// <summary>Gets whether the action reported a release edge for this frame.</summary>
        internal bool ReleasedThisFrame { get; }

        /// <summary>Gets whether a delayed click completed for any source this frame.</summary>
        internal bool ClickCompletedThisFrame { get; }

        /// <summary>Gets whether a delayed release completed for any source this frame.</summary>
        internal bool ReleaseCompletedThisFrame { get; }

        /// <summary>Gets the held duration carried by the first delayed release completion this frame.</summary>
        internal float ReleaseHeldDuration { get; }

        /// <summary>Gets which sources are held.</summary>
        internal ulong HeldMask { get; }

        /// <summary>Gets which sources reported a press edge.</summary>
        internal ulong PressedMask { get; }

        /// <summary>Gets which sources reported a release edge.</summary>
        internal ulong ReleasedMask { get; }

        /// <summary>Gets which sources completed a delayed click.</summary>
        internal ulong ClickCompletedMask { get; }

        /// <summary>Gets which sources completed a delayed release.</summary>
        internal ulong ReleaseCompletedMask { get; }
    }
}
