using System;
using System.Collections.Generic;
#if !GODOT
using MajdataPlay.Utils;
using UnityEngine.InputSystem;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;
#endif

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Maps the mouse to sensors and outer buttons when touchscreen input is absent.</summary>
    internal sealed class MouseTouchPanelDevice : ITouchPanelDevice, IButtonRingDevice
    {
        readonly PointerInputState _state = new();

        public bool IsConnected { get; private set; }
        public ReadOnlySpan<int> ButtonClickedCount => _state.ButtonClickedCount;
        public ReadOnlySpan<int> SensorClickedCount => _state.SensorClickedCount;

        public void OnPreUpdate()
        {
            _state.BeginFrame();
            try
            {
#if GODOT
                var input = GodotPlayer.PlayerSession.Instance.Controls;
                IsConnected = input.HasMouse || Godot.OS.HasFeature("pc");
                if (IsConnected && ScreenTouchMapper.IsInitialized && !input.HasScreenTouches)
                {
                    input.SampleMouse(_state);
                }
#elif UNITY_STANDALONE || UNITY_EDITOR
                var mouse = Mouse.current;
                IsConnected = mouse != null;
                var camera = SceneSwitcher.MainCamera;
                if (mouse == null || Touch.activeTouches.Count > 0 ||
                    !ScreenTouchMapper.IsInitialized || camera == null || !mouse.leftButton.isPressed)
                    return;
                _state.AddPointer(1, mouse.position.value, 0, false, camera, pressTicks: 0);
#else
                IsConnected = false;
#endif
            }
            finally
            {
                // Also publishes released states on disconnect or touch-priority suppression.
                _state.EndFrame();
            }
        }

        /// <summary>Gets the individual mouse clicks for an outer button in the current frame.</summary>
        /// <param name="index">The physical button index.</param>
        /// <returns>The clicks ordered by timestamp.</returns>
        public IReadOnlyList<PointerInputState.Click> GetButtonClicks(int index) => _state.GetButtonClicks(index);

        /// <summary>Gets the individual mouse clicks for a sensor in the current frame.</summary>
        /// <param name="index">The physical sensor index.</param>
        /// <returns>The clicks ordered by timestamp.</returns>
        public IReadOnlyList<PointerInputState.Click> GetSensorClicks(int index) => _state.GetSensorClicks(index);

        public void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) =>
            _state.ReadButtons(states, hadOn, hadOff);
        /// <inheritdoc/>
        public void ReadButtonEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks)
        {
            _state.ReadButtonEdgeTicks(pressTicks, releaseTicks);
            // A mapped state change without a pointer click can still receive a synthetic buffer timestamp.
            pressTicks[..12].Clear();
        }
        public void ReadTouchPanel(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) =>
            _state.ReadTouchPanel(states, hadOn, hadOff);
        /// <inheritdoc/>
        public void ReadTouchPanelEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks)
        {
            _state.ReadTouchPanelEdgeTicks(pressTicks, releaseTicks);
            pressTicks[..35].Clear();
        }
        public bool IsButtonCurrentlyOn(int index) => _state.IsButtonCurrentlyOn(index);
        public bool IsSensorCurrentlyOn(int index) => _state.IsSensorCurrentlyOn(index);
    }
}
