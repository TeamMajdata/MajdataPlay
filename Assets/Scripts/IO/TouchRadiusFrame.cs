using MajdataPlay.Settings;
using System;
#if GODOT
using Godot;
#else
using UnityEngine;
#endif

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

        /// <summary>Display mode captured before any device is sampled.</summary>
        private static TouchRadiusMode s_mode;

        /// <summary>Gets whether this frame should collect contacts.</summary>
        internal static bool Enabled => s_mode is TouchRadiusMode.Base or TouchRadiusMode.All;

        /// <summary>Gets the recorded contacts until the next input update.</summary>
        internal static ReadOnlySpan<Sample> Samples => s_samples.AsSpan(0, s_count);

        /// <summary>Discards previous contacts even if input sampling is interrupted.</summary>
        /// <param name="mode">The overlay mode for all contacts in this frame.</param>
        internal static void Begin(TouchRadiusMode mode)
        {
            s_count = 0;
            s_mode = mode;
        }

        /// <summary>Records one mapped contact before it merges with the other fingers.</summary>
        /// <param name="position">World XY used for the sensor lookup.</param>
        /// <param name="radius">Base radius after overrides and physical touch adjustment.</param>
        /// <param name="packed">Final pointer bits, including any sensor-only rerouting.</param>
        /// <param name="extraA">Extra radius for group A.</param>
        /// <param name="extraB">Extra radius for group B.</param>
        /// <param name="extraC">Extra radius for group C.</param>
        /// <param name="extraD">Extra radius for group D.</param>
        /// <param name="extraE">Extra radius for group E.</param>
        internal static void Add(Vector2 position, float radius, ulong packed,
            float extraA, float extraB, float extraC, float extraD, float extraE)
        {
            if (!Enabled || s_count == Capacity || !float.IsFinite(radius) ||
#if GODOT
                !position.IsFinite())
#else
                !float.IsFinite(position.x) || !float.IsFinite(position.y))
#endif
            {
                return;
            }

            s_samples ??= new Sample[Capacity];
            s_samples[s_count++] = new Sample(position, radius, packed, extraA, extraB, extraC, extraD, extraE,
                includeGroups: s_mode == TouchRadiusMode.All);
        }

        /// <summary>Describes the sampling boundary and hit state of one physical sensor group.</summary>
        internal readonly struct GroupRadius
        {
            /// <summary>Gets the distance to the group's outermost sampled ring.</summary>
            internal float Reach { get; }

            /// <summary>Gets whether this contact triggered a sensor in the group.</summary>
            internal bool Hit { get; }

            /// <summary>Matches the radial steps in MobileTouchPanelHelper.PositionHandle.</summary>
            /// <param name="radius">Adjusted base radius.</param>
            /// <param name="extra">Additional reach for this group.</param>
            /// <param name="hits">Sensor bits remaining after applying the group mask.</param>
            internal GroupRadius(float radius, float extra, ulong hits)
            {
                // The mapper samples (i + 1) * step while i < groupRadius / step.
                const float step = ScreenTouchMapper.FINGER_RADIUS_SEGMENT_LENGTH;
                var reach = Mathf.Ceil(Mathf.Max(radius, radius + extra) / step) * step;
                Reach = float.IsFinite(reach) ? reach : 0f;
                Hit = hits != 0;
            }
        }

        /// <summary>Describes one contact independently of any other fingers on the same sensor.</summary>
        internal readonly struct Sample
        {
            /// <summary>Gets the position on the playfield.</summary>
            internal Vector2 Position { get; }

            /// <summary>Gets the adjusted base radius in world units.</summary>
            internal float Radius { get; }

            /// <summary>Gets whether the contact triggered an outer button.</summary>
            internal bool IsButton { get; }

            /// <summary>Gets whether the contact triggered an inner sensor.</summary>
            internal bool IsSensor { get; }

            /// <summary>Gets the sampling result for group A.</summary>
            internal GroupRadius A { get; }

            /// <summary>Gets the sampling result for group B.</summary>
            internal GroupRadius B { get; }

            /// <summary>Gets the sampling result for group C.</summary>
            internal GroupRadius C { get; }

            /// <summary>Gets the sampling result for group D.</summary>
            internal GroupRadius D { get; }

            /// <summary>Gets the sampling result for group E.</summary>
            internal GroupRadius E { get; }

            /// <summary>Stores final routing and optionally the five group radii for a single contact.</summary>
            /// <param name="position">Playfield coordinates.</param>
            /// <param name="radius">Adjusted base radius.</param>
            /// <param name="packed">Final sensor, button and routing bits.</param>
            /// <param name="extraA">Extra radius for group A.</param>
            /// <param name="extraB">Extra radius for group B.</param>
            /// <param name="extraC">Extra radius for group C.</param>
            /// <param name="extraD">Extra radius for group D.</param>
            /// <param name="extraE">Extra radius for group E.</param>
            /// <param name="includeGroups">Whether to calculate the five sampled group rings.</param>
            internal Sample(Vector2 position, float radius, ulong packed,
                float extraA, float extraB, float extraC, float extraD, float extraE, bool includeGroups = true)
                : this()
            {
                // Routed A buttons remain in bits 0-7 with bit 63 set for sensor-only contacts.
                var buttons = packed & 0xffUL;
                var sensors = (packed >> 12) & ((1UL << 34) - 1);
                if ((packed & (1UL << 63)) != 0)
                {
                    sensors |= buttons;
                    buttons = 0;
                }

                Position = position;
                Radius = radius;
                IsButton = buttons != 0;
                IsSensor = sensors != 0;
                if (!includeGroups)
                {
                    // Zero reach suppresses each dashed ring, including those coincident with the base.
                    return;
                }

                A = new GroupRadius(radius, extraA, sensors & 0xffUL);
                B = new GroupRadius(radius, extraB, sensors & (0xffUL << 8));
                C = new GroupRadius(radius, extraC, sensors & (3UL << 16));
                D = new GroupRadius(radius, extraD, sensors & (0xffUL << 18));
                E = new GroupRadius(radius, extraE, sensors & (0xffUL << 26));
            }
        }
    }
}
