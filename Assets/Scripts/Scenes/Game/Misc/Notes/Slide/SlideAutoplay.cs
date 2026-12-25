#nullable enable
using MajdataPlay.Numerics;
using System;
#if GODOT
using Godot;
#else
using UnityEngine;
#endif

namespace MajdataPlay.Scenes.Game.Notes.Slide
{
    /// <summary>Samples the original DJAuto slide paths independently of the host's visual objects.</summary>
    internal static class SlideAutoplay
    {
        /// <summary>Advances the simulated finger on a single or connected slide.</summary>
        /// <param name="progress">The last position sampled, in turns of the entire path.</param>
        /// <param name="currentProgress">The normalized position of the star at this frame.</param>
        /// <param name="ratio">The original slide length relative to fourteen bars.</param>
        /// <param name="position">Interpolates a world position from the slide poses.</param>
        /// <param name="press">Submits the sampled touch to the active note manager.</param>
        internal static void Advance(ref float progress, float currentProgress, float ratio,
                                     Func<float, Vector3> position, Action<Vector3, float> press)
        {
            const float DJAUTO_SIMULATE_RAD = 0.3f;
            const float DJAUTO_MAX_PROGRESS_PER_FRAME = 0.2f;
            var step = MathF.Min((currentProgress - progress) / (8 * ratio), DJAUTO_MAX_PROGRESS_PER_FRAME);
            var delta = 0f;
            for (; ; )
            {
                var cubeRay = position(progress);
                press(cubeRay, DJAUTO_SIMULATE_RAD);

                if (delta > DJAUTO_MAX_PROGRESS_PER_FRAME ||
                   delta + step > DJAUTO_MAX_PROGRESS_PER_FRAME ||
                   progress >= currentProgress)
                {
                    break;
                }
                delta += step;
                progress += step;
            }
            progress = progress.Clamp(0, currentProgress);
        }

        /// <summary>Advances all three original Wi-Fi fingers using their individual radii.</summary>
        /// <param name="progress">The last normalized position sampled.</param>
        /// <param name="currentProgress">The normalized position at this frame.</param>
        /// <param name="startPos">The common start position on the ring.</param>
        /// <param name="ends">The original three target positions in branch order.</param>
        /// <param name="press">Submits the sampled touch to the active note manager.</param>
        internal static void AdvanceWifi(ref float progress, float currentProgress, Vector3 startPos,
                                         ReadOnlySpan<Vector3> ends, Action<Vector3, float> press)
        {
            var step = (currentProgress - progress) / 4;
            for (; ; progress += step)
            {
                for (var j = 0; j < 3; j++)
                {
                    float rad;
                    if (j == 1)
                    {
                        rad = 0.8f;
                    }
                    else
                    {
                        rad = 0.15f;
                    }
                    var pos = (ends[j] - startPos) * progress.Clamp(0, 1) + startPos;
                    press(pos, rad);
                }
                if (progress >= currentProgress)
                {
                    break;
                }
            }
            progress = progress.Clamp(0, currentProgress);
        }
    }
}
