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
}
