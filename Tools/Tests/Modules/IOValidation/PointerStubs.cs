using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public float magnitude => MathF.Sqrt(x * x + y * y);
        public static implicit operator Vector3(Vector2 value) => new(value.x, value.y, 0);
    }

    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
    }

    public sealed class Camera { }
}

namespace UnityEngine.InputSystem.Controls
{
    public sealed class Vector2Control { public Vector2 value { get; set; } }
}

namespace UnityEngine.InputSystem
{
    public enum TouchPhase
    {
        None,
        Began,
        Moved,
        Ended,
        Canceled,
        Stationary,
    }

    public sealed class Touchscreen { public static Touchscreen? current { get; set; } }

    public sealed class Mouse
    {
        public static Mouse? current { get; set; }
        public Controls.ButtonControl leftButton { get; } = new();
        public Controls.Vector2Control position { get; } = new();
    }

    /// <summary>Exposes the frame states read by the production gamepad sampler.</summary>
    public sealed class Gamepad
    {
        /// <summary>Holds the controls indexed by the gamepad button enum.</summary>
        private readonly Controls.ButtonControl[] _buttons = new Controls.ButtonControl[Enum.GetValues<LowLevel.GamepadButton>().Length];

        /// <summary>Gets or sets the device returned by the Unity Input System stub.</summary>
        public static Gamepad? current { get; set; }

        /// <summary>Creates controls for each supported gamepad button.</summary>
        public Gamepad()
        {
            for (var i = 0; i < _buttons.Length; i++)
            {
                _buttons[i] = new Controls.ButtonControl();
            }
        }

        /// <summary>Gets the control for the requested button.</summary>
        /// <param name="button">The button whose frame state is read.</param>
        /// <exception cref="IndexOutOfRangeException"><paramref name="button"/> is not a supported button.</exception>
        public Controls.ButtonControl this[LowLevel.GamepadButton button]
        {
            get => _buttons[(int)button];
        }
    }
}

namespace UnityEngine.InputSystem.EnhancedTouch
{
    public struct Touch
    {
        public static IReadOnlyList<Touch> activeTouches { get; set; } = Array.Empty<Touch>();
        public bool valid { get; set; }
        public int touchId { get; set; }
        public Vector2 radius { get; set; }
        public Vector2 screenPosition { get; set; }
        public TouchPhase phase { get; set; }
        public double startTime { get; set; }
        public double time { get; set; }
        public bool began => phase == TouchPhase.Began;
        public bool ended => phase == TouchPhase.Ended || phase == TouchPhase.Canceled;
    }
}

namespace MajdataPlay
{
    internal static class SceneSwitcher
    {
        public static UnityEngine.Camera? MainCamera { get; set; } = new();
    }
}

namespace MajdataPlay.Utils { }

namespace MajdataPlay.IO
{
    // Geometry/raycast is outside this protocol harness. Each test assigns the
    // packed result for a symbolic position and exercises production samplers,
    // frame state, per-pointer histories, and click counting without Unity.
    internal static class ScreenTouchMapper
    {
        public static bool IsInitialized { get; set; } = true;
        public static bool UseOuterTouchAsSensor { get; set; }
        public static readonly Dictionary<int, ulong> PositionReports = new();
        public static int SampleCount { get; set; }

        public static void PositionToSensorState(Span<bool> sensors, Span<bool> buttons,
            UnityEngine.Camera camera, UnityEngine.Vector3 position, float radius,
            ref ulong positionData, ref bool sensorOnly)
        {
            // 与生产实现一致：没有相机或映射表未就绪时不给任何结果，交由调用方释放旧触点。
            if (!IsInitialized || camera == null)
                return;
            SampleCount++;
            PositionReports.TryGetValue((int)position.x, out var report);
            sensorOnly |= (report & (1UL << 63)) != 0;
            var useSensors = UseOuterTouchAsSensor || sensorOnly;
            for (var i = 0; i < 34; i++) sensors[i] |= (report & (1UL << (i + 12))) != 0;
            for (var i = 0; i < 12; i++)
            {
                if (useSensors && i < 8) sensors[i] |= (report & (1UL << i)) != 0;
                else buttons[i] |= (report & (1UL << i)) != 0;
            }
            positionData = report | (useSensors ? 1UL << 63 : 0);
        }
    }
}
