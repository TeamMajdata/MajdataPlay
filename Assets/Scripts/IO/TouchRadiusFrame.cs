using MajdataPlay.Settings;
using System;
using UnityEngine;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Collects the screen mapper's final per-pointer results on the main thread.</summary>
    internal static class TouchRadiusFrame
    {
        /// <summary>Bounds debug work without limiting the input devices or their click counts.</summary>
        internal const int Capacity = 64;

        /// <summary>Reuses storage across frames and allocates only on the first visible touch.</summary>
        private static Sample[]? s_samples;

        /// <summary>Number of contacts in the current input update.</summary>
        private static int s_count;

        /// <summary>Gets the selected comparison group for this input update.</summary>
        internal static TouchRadiusMode Mode { get; private set; }

        /// <summary>Gets whether this frame should collect contacts.</summary>
        internal static bool Enabled => Mode != TouchRadiusMode.Off;

        /// <summary>Gets the recorded contacts until the next input update.</summary>
        internal static ReadOnlySpan<Sample> Samples => s_samples.AsSpan(0, s_count);

        /// <summary>Discards previous contacts even if input sampling is interrupted.</summary>
        /// <param name="mode">The display mode at the start of the frame.</param>
        internal static void Begin(TouchRadiusMode mode)
        {
            s_count = 0;
            Mode = mode is >= TouchRadiusMode.Base and <= TouchRadiusMode.E ? mode : TouchRadiusMode.Off;
        }

        /// <summary>Records one mapped contact before it merges with the other fingers.</summary>
        /// <param name="position">World XY used for the sensor lookup.</param>
        /// <param name="radius">Base radius after overrides and physical touch adjustment.</param>
        /// <param name="extra">Extra radius of the selected sensor group.</param>
        /// <param name="packed">Final pointer bits, including any sensor-only rerouting.</param>
        internal static void Add(Vector2 position, float radius, float extra, ulong packed)
        {
            if (!Enabled || s_count == Capacity || !float.IsFinite(radius) || !float.IsFinite(extra) ||
                !float.IsFinite(position.x) || !float.IsFinite(position.y))
            {
                return;
            }

            // The mapper keeps routed A buttons in bits 0-7 and marks sensor-only contacts with bit 63.
            var buttons = packed & 0xffUL;
            var sensors = (packed >> 12) & ((1UL << 34) - 1);
            if ((packed & (1UL << 63)) != 0)
            {
                sensors |= buttons;
                buttons = 0;
            }
            var groupMask = Mode switch
            {
                TouchRadiusMode.A => 0xffUL,
                TouchRadiusMode.B => 0xffUL << 8,
                TouchRadiusMode.C => 3UL << 16,
                TouchRadiusMode.D => 0xffUL << 18,
                TouchRadiusMode.E => 0xffUL << 26,
                _ => 0UL
            };

            // PositionHandle samples (i + 1) * step while i < groupRadius / step.
            const float step = ScreenTouchMapper.FINGER_RADIUS_SEGMENT_LENGTH;
            var reach = groupMask == 0 ? 0f : Mathf.Ceil(Mathf.Max(radius, radius + extra) / step) * step;
            if (!float.IsFinite(reach))
            {
                return;
            }
            s_samples ??= new Sample[Capacity];
            s_samples[s_count++] = new Sample(position, radius, reach, buttons != 0, sensors != 0, (sensors & groupMask) != 0);
        }

        /// <summary>Describes one contact independently of any other fingers on the same sensor.</summary>
        internal readonly struct Sample
        {
            /// <summary>Gets the position on the playfield.</summary>
            internal Vector2 Position { get; }

            /// <summary>Gets the adjusted base radius in world units.</summary>
            internal float Radius { get; }

            /// <summary>Gets the outermost sample distance for the selected group, or zero in base mode.</summary>
            internal float Reach { get; }

            /// <summary>Gets whether the contact triggered an outer button.</summary>
            internal bool IsButton { get; }

            /// <summary>Gets whether the contact triggered an inner sensor.</summary>
            internal bool IsSensor { get; }

            /// <summary>Gets whether a sensor in the selected group was triggered.</summary>
            internal bool GroupHit { get; }

            /// <summary>Stores a contact for the current frame.</summary>
            /// <param name="position">Playfield coordinates.</param>
            /// <param name="radius">Adjusted base radius.</param>
            /// <param name="reach">Selected group sample distance.</param>
            /// <param name="isButton">Whether an outer button was pressed.</param>
            /// <param name="isSensor">Whether an inner sensor was pressed.</param>
            /// <param name="groupHit">Whether a selected sensor was pressed.</param>
            internal Sample(Vector2 position, float radius, float reach, bool isButton, bool isSensor, bool groupHit)
            {
                Position = position;
                Radius = radius;
                Reach = reach;
                IsButton = isButton;
                IsSensor = isSensor;
                GroupHit = groupHit;
            }
        }
    }
}
