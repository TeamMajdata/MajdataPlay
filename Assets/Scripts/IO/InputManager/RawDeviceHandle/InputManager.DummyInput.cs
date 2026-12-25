using MajdataPlay.Diagnostics;
using System;
using System.Collections.Generic;
#if GODOT
using Godot;
#else
using UnityEngine;
using UnityEngine.Profiling;
#endif

#nullable enable
namespace MajdataPlay.IO
{
    internal static unsafe partial class InputManager
    {
        public const int TOUCH_ANGLE_SMAPLE_COUNT = ScreenTouchMapper.TOUCH_ANGLE_SMAPLE_COUNT;
        public const float FINGER_RADIUS_SEGMENT_LENGTH = ScreenTouchMapper.FINGER_RADIUS_SEGMENT_LENGTH;

        public static float? Override_TouchSimulationRadius
        {
            get => ScreenTouchMapper.Override_TouchSimulationRadius;
            set => ScreenTouchMapper.Override_TouchSimulationRadius = value;
        }
        public static float? Override_TouchAAreaExtraRadius
        {
            get => ScreenTouchMapper.Override_TouchAAreaExtraRadius;
            set => ScreenTouchMapper.Override_TouchAAreaExtraRadius = value;
        }
        public static float? Override_TouchBAreaExtraRadius
        {
            get => ScreenTouchMapper.Override_TouchBAreaExtraRadius;
            set => ScreenTouchMapper.Override_TouchBAreaExtraRadius = value;
        }
        public static float? Override_TouchCAreaExtraRadius
        {
            get => ScreenTouchMapper.Override_TouchCAreaExtraRadius;
            set => ScreenTouchMapper.Override_TouchCAreaExtraRadius = value;
        }
        public static float? Override_TouchDAreaExtraRadius
        {
            get => ScreenTouchMapper.Override_TouchDAreaExtraRadius;
            set => ScreenTouchMapper.Override_TouchDAreaExtraRadius = value;
        }
        public static float? Override_TouchEAreaExtraRadius
        {
            get => ScreenTouchMapper.Override_TouchEAreaExtraRadius;
            set => ScreenTouchMapper.Override_TouchEAreaExtraRadius = value;
        }
        public static bool UseOuterTouchAsSensor
        {
            get => ScreenTouchMapper.UseOuterTouchAsSensor;
            set => ScreenTouchMapper.UseOuterTouchAsSensor = value;
        }
        public static bool UseGameplayTouchEnhancementFeatures
        {
            get => ScreenTouchMapper.UseGameplayTouchEnhancementFeatures;
            set => ScreenTouchMapper.UseGameplayTouchEnhancementFeatures = value;
        }
        public static float TouchButtonRingEdge
        {
            get => ScreenTouchMapper.TouchButtonRingEdge;
            set => ScreenTouchMapper.TouchButtonRingEdge = value;
        }
        public static float FingerRadius => ScreenTouchMapper.FingerRadius;
        public static ReadOnlySpan<Vector4> UnitCircle => ScreenTouchMapper.UnitCircle;
        public static ReadOnlySpan<ulong> TouchPanelPositionSamples => ScreenTouchMapper.TouchPanelPositionSamples;
        public static Vector4 SubScreenEdge
        {
            get => ScreenTouchMapper.SubScreenEdge;
            set => ScreenTouchMapper.SubScreenEdge = value;
        }

        /// <summary>Writes the merged touchscreen and mouse input for the current frame.</summary>
        /// <param name="buttonStates">Receives all 12 pointer button states.</param>
        /// <param name="buttonPressTicks">Receives the earliest known press time for each active button, or zero.</param>
        /// <param name="sensorStates">Receives all 34 physical pointer sensor states.</param>
        /// <param name="sensorPressTicks">Receives the earliest known press time for each active sensor, or zero.</param>
        private static void UpdatePointerInput(Span<SwitchStatus> buttonStates,
            Span<long> buttonPressTicks,
            Span<SwitchStatus> sensorStates,
            Span<long> sensorPressTicks)
        {
#if !GODOT
            using (UnityProfiler.Create("InputManager.UpdatePointerInput"))
#endif
            {
                var screen = GameDeviceManager.ScreenTouchPanel;
                var mouse = GameDeviceManager.MouseTouchPanel;
                ITouchPanelDevice screenPanel = screen;
                ITouchPanelDevice mousePanel = mouse;
                IButtonRingDevice screenButtons = screen;
                IButtonRingDevice mouseButtons = mouse;
                Span<bool> screenStates = stackalloc bool[35];
                Span<bool> mouseStates = stackalloc bool[35];
                Span<bool> hadOn = stackalloc bool[35];
                Span<bool> hadOff = stackalloc bool[35];
                Span<long> screenPressTicks = stackalloc long[35];
                Span<long> mousePressTicks = stackalloc long[35];
                Span<long> releaseTicks = stackalloc long[35];

                screenPanel.ReadTouchPanel(screenStates, hadOn, hadOff);
                screenPanel.ReadTouchPanelEdgeTicks(screenPressTicks, releaseTicks);
                for (var i = 0; i < 34; i++)
                {
                    screenStates[i] |= hadOn[i];
                }
                mousePanel.ReadTouchPanel(mouseStates, hadOn, hadOff);
                mousePanel.ReadTouchPanelEdgeTicks(mousePressTicks, releaseTicks);
                for (var i = 0; i < 34; i++)
                {
                    var state = screenStates[i] || mouseStates[i] || hadOn[i];
                    sensorStates[i] = state ? SwitchStatus.On : SwitchStatus.Off;
                    sensorPressTicks[i] = state ? Earliest(screenPressTicks[i], mousePressTicks[i]) : 0;
                }

                screenButtons.ReadButtons(screenStates, hadOn, hadOff);
                screenButtons.ReadButtonEdgeTicks(screenPressTicks, releaseTicks);
                for (var i = 0; i < 12; i++)
                {
                    screenStates[i] |= hadOn[i];
                }
                mouseButtons.ReadButtons(mouseStates, hadOn, hadOff);
                mouseButtons.ReadButtonEdgeTicks(mousePressTicks, releaseTicks);
                for (var i = 0; i < 12; i++)
                {
                    var state = screenStates[i] || mouseStates[i] || hadOn[i];
                    buttonStates[i] = state ? SwitchStatus.On : SwitchStatus.Off;
                    buttonPressTicks[i] = state ? Earliest(screenPressTicks[i], mousePressTicks[i]) : 0;
                }

            }
        }

        /// <summary>Merges the frame's pointer clicks and supported device presses into the logical gameplay zones.</summary>
        /// <param name="buttonPressTicks">The first known press timestamps from the merged button states.</param>
        /// <param name="sensorPressTicks">The first known press timestamps after combining C1 and C2.</param>
        private static void UpdateGameplayClicks(ReadOnlySpan<long> buttonPressTicks, ReadOnlySpan<long> sensorPressTicks)
        {
            var screen = GameDeviceManager.ScreenTouchPanel;
            var mouse = GameDeviceManager.MouseTouchPanel;
            for (var i = 0; i < InputClickFrame.ButtonCount; i++)
            {
                var clicks = s_clickFrame.GetButtonBuffer(i);
#if !(UNITY_ANDROID || UNITY_IOS || GODOT_ANDROID || GODOT_IOS)
                if (_btnStatusInThisFrame[i] != SwitchStatus.On)
                {
                    continue;
                }
#endif
                CopyPointerClickTicks(screen.GetButtonClicks(i), mouse.GetButtonClicks(i), clicks);
                if (_btnStatusInPreviousFrame[i] == SwitchStatus.Off)
                {
#if UNITY_ANDROID || UNITY_IOS || GODOT_ANDROID || GODOT_IOS
                    if (ButtonRing.IsOn(i) || ButtonRing.IsHadOn(i))
                    {
                        var ticks = ButtonRing.GetPressTicks(i);
                        var position = clicks.BinarySearch(ticks, ClickTickComparer);
                        clicks.Insert(position < 0 ? ~position : position, ticks);
                    }
#else
                    // A merged hardware/state edge with no pointer record still contributes one click.
                    if (clicks.Count == 0)
                    {
                        clicks.Add(buttonPressTicks[i]);
                    }
#endif
                }
            }

            const int TouchPanelCenter = (int)SensorArea.C;
            for (var i = 0; i < InputClickFrame.SensorCount; i++)
            {
#if !(UNITY_ANDROID || UNITY_IOS || GODOT_ANDROID || GODOT_IOS)
                if (_sensorStatusInThisFrame[i] != SwitchStatus.On)
                {
                    continue;
                }
#endif
                var clicks = s_clickFrame.GetSensorBuffer(i);
                if (i == TouchPanelCenter)
                {
                    MergeCenterClicks(screen.GetSensorClicks(TouchPanelCenter), screen.GetSensorClicks(TouchPanelCenter + 1),
                        mouse.GetSensorClicks(TouchPanelCenter), mouse.GetSensorClicks(TouchPanelCenter + 1), clicks);
                }
                else
                {
                    var physicalIndex = i < TouchPanelCenter ? i : i + 1;
                    CopyPointerClickTicks(screen.GetSensorClicks(physicalIndex), mouse.GetSensorClicks(physicalIndex), clicks);
                }

#if !(UNITY_ANDROID || UNITY_IOS || GODOT_ANDROID || GODOT_IOS)
                if (_sensorStatusInPreviousFrame[i] == SwitchStatus.Off && clicks.Count == 0)
                {
                    clicks.Add(sensorPressTicks[i]);
                }
#endif
            }
        }
        /// <summary>Compares click times while keeping undated clicks after dated clicks.</summary>
        private static readonly IComparer<long> ClickTickComparer = Comparer<long>.Create(PointerInputState.CompareClickTicks);

        /// <summary>Collects each source's distinct center contacts while retaining the logical center's click limit.</summary>
        /// <param name="screenC1">The screen contacts in physical C1.</param>
        /// <param name="screenC2">The screen contacts in physical C2.</param>
        /// <param name="mouseC1">The mouse clicks in physical C1.</param>
        /// <param name="mouseC2">The mouse clicks in physical C2.</param>
        /// <param name="destination">Receives up to the larger physical-half count in timestamp order.</param>
        internal static void MergeCenterClicks(IReadOnlyList<PointerInputState.Click> screenC1,
            IReadOnlyList<PointerInputState.Click> screenC2, IReadOnlyList<PointerInputState.Click> mouseC1,
            IReadOnlyList<PointerInputState.Click> mouseC2, List<long> destination)
        {
            destination.Clear();
            AppendCenterClicksForDevice(screenC1, screenC2, destination);
            AppendCenterClicksForDevice(mouseC1, mouseC2, destination);

            var maxCount = Math.Max(screenC1.Count + mouseC1.Count, screenC2.Count + mouseC2.Count);
            if (destination.Count > 1)
            {
                destination.Sort(ClickTickComparer);
            }
            if (destination.Count > maxCount)
            {
                destination.RemoveRange(maxCount, destination.Count - maxCount);
            }
            while (destination.Count < maxCount)
            {
                destination.Add(0);
            }
        }

        /// <summary>Appends clicks from both halves, counting each pointer only once across the two halves.</summary>
        /// <param name="c1">The device clicks in physical C1.</param>
        /// <param name="c2">The device clicks in physical C2.</param>
        /// <param name="destination">The list receiving distinct contact times.</param>
        static void AppendCenterClicksForDevice(IReadOnlyList<PointerInputState.Click> c1,
            IReadOnlyList<PointerInputState.Click> c2, List<long> destination)
        {
            for (var i = 0; i < c1.Count; i++)
            {
                destination.Add(c1[i].Ticks);
            }
            for (var j = 0; j < c2.Count; j++)
            {
                var click = c2[j];
                var firstHalfIndex = 0;
                while (firstHalfIndex < c1.Count && c1[firstHalfIndex].PointerId != click.PointerId)
                {
                    firstHalfIndex++;
                }
                if (firstHalfIndex == c1.Count)
                {
                    destination.Add(click.Ticks);
                }
            }
        }

        /// <summary>Copies independent screen and mouse clicks into a logical zone.</summary>
        /// <param name="screenClicks">The clicks sampled from the screen.</param>
        /// <param name="mouseClicks">The clicks sampled from the mouse.</param>
        /// <param name="destination">The cleared buffer receiving the sorted timestamps.</param>
        private static void CopyPointerClickTicks(IReadOnlyList<PointerInputState.Click> screenClicks,
            IReadOnlyList<PointerInputState.Click> mouseClicks, List<long> destination)
        {
            for (var i = 0; i < screenClicks.Count; i++)
            {
                destination.Add(screenClicks[i].Ticks);
            }
            for (var i = 0; i < mouseClicks.Count; i++)
            {
                destination.Add(mouseClicks[i].Ticks);
            }
            if (screenClicks.Count > 0 && mouseClicks.Count > 0)
            {
                destination.Sort(ClickTickComparer);
            }
        }
    }
}
