using MajdataPlay.Diagnostics;
using MajdataPlay.Numerics;
using MajdataPlay.Utils;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Security.Policy;
using System.Threading;
#if !GODOT
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
#endif
#nullable enable
namespace MajdataPlay.IO
{
    internal static unsafe partial class InputManager
    {
        /// <summary>Gets whether the focused text field consumes keyboard game-button input.</summary>
        public static bool SuppressKeyboardGameButtons
        {
            get
            {
#if GODOT
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                return tree?.Root.GuiGetFocusOwner() is Godot.LineEdit;
#else
                var selected = EventSystem.current?.currentSelectedGameObject;
                return selected != null && selected.TryGetComponent<TMPro.TMP_InputField>(out var input)
                    && input.isActiveAndEnabled && input.isFocused;
#endif
            }
        }

        public static bool IsTouchPanelConnected
        {
            get
            {
#if UNITY_STANDALONE
                return TouchPanel.IsConnected;
#else
                return false;
#endif
            }
        }
        public static bool IsButtonRingConnected
        {
            get
            {
#if UNITY_STANDALONE
                return ButtonRing.IsConnected;
#else
                return false;
#endif
            }
        }
        public static ReadOnlySpan<SwitchStatus> ButtonStatusInThisFrame
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _btnStatusInThisFrame;
        }
        public static ReadOnlySpan<SwitchStatus> ButtonStatusInPreviousFrame
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _btnStatusInPreviousFrame;
        }
        public static ReadOnlySpan<SwitchStatus> SensorStatusInThisFrame
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _sensorStatusInThisFrame;
        }
        public static ReadOnlySpan<SwitchStatus> SensorStatusInPreviousFrame
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _sensorStatusInPreviousFrame;
        }
        /// <summary>Gets the gameplay clicks published by the last completed input update.</summary>
        internal static InputClickFrame.View ClicksInThisFrame
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _publishedClicks;
        }
        /// <summary>Gets the UI input frame published by the last completed input update.</summary>
        internal static UiInputFrame CurrentUiFrame
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _publishedUiFrame;
        }
        /// <summary>Gets the generation that identifies the current input reset epoch.</summary>
        internal static uint UiInputGeneration
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _uiInputGeneration;
        }
        public static ref readonly InputControlState GetButtonState(ButtonZone zone)
        {
            ThrowIfButtonIndexOutOfRange(zone);
            return ref _buttonControlStates[(int)zone];
        }
        public static ref readonly InputControlState GetSensorState(SensorArea area)
        {
            ThrowIfSensorIndexOutOfRange(area);
            return ref _sensorControlStates[(int)area];
        }
        public static bool IsButtonPressedInThisFrame(ButtonZone zone)
        {
            return GetButtonState(zone).PressedThisFrame;
        }
        public static bool IsSensorPressedInThisFrame(SensorArea area)
        {
            return GetSensorState(area).PressedThisFrame;
        }
        public static bool IsButtonClickCompletedInThisFrame(ButtonZone zone)
        {
            return GetButtonState(zone).ClickCompletedThisFrame;
        }
        public static bool IsSensorClickCompletedInThisFrame(SensorArea area)
        {
            return GetSensorState(area).ClickCompletedThisFrame;
        }
        public static ReadOnlySpan<bool> TouchPanelRawData
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return _sensorStates.Span;
            }
        }

        public static event EventHandler<InputEventArgs>? OnAnyAreaTrigger;

        static TimeSpan _btnDebounceThresholdMs = TimeSpan.Zero;
        static TimeSpan _sensorDebounceThresholdMs = TimeSpan.Zero;

        /// <summary>The storage for gameplay click records, reused on the main thread.</summary>
        private static readonly InputClickFrame s_clickFrame = new();

        /// <summary>The read-only view of the most recently completed input update.</summary>
        private static InputClickFrame.View _publishedClicks;

        /// <summary>Reused storage for one read-only snapshot of all UI controls.</summary>
        private static readonly UiInputFrame.Buffer s_uiBuffer = new();

        /// <summary>The UI input frame published by the most recent completed input update.</summary>
        private static UiInputFrame _publishedUiFrame;

        /// <summary>The generation bumped whenever a scene reset invalidates all sampled UI input.</summary>
        private static uint _uiInputGeneration = 1;

        readonly static ReadOnlyMemory<Button> _buttons = CreateButtons();
        readonly static TimeSpan[] _btnLastTriggerTimes = new TimeSpan[12];
        readonly static SwitchStatus[] _btnStatusInPreviousFrame = new SwitchStatus[12];
        readonly static SwitchStatus[] _btnStatusInThisFrame = new SwitchStatus[12];
        readonly static InputControlState[] _buttonControlStates = new InputControlState[12];

        readonly static ReadOnlyMemory<Sensor> _sensors = new Sensor[33]
        {
            new Sensor()
            {
                Area = SensorArea.A1,
            },
            new Sensor()
            {
                Area = SensorArea.A2,
            },
            new Sensor()
            {
                Area = SensorArea.A3,
            },
            new Sensor()
            {
                Area = SensorArea.A4,
            },
            new Sensor()
            {
                Area = SensorArea.A5,
            },
            new Sensor()
            {
                Area = SensorArea.A6,
            },
            new Sensor()
            {
                Area = SensorArea.A7,
            },
            new Sensor()
            {
                Area = SensorArea.A8,
            },
            new Sensor()
            {
                Area = SensorArea.B1,
            },
            new Sensor()
            {
                Area = SensorArea.B2,
            },
            new Sensor()
            {
                Area = SensorArea.B3,
            },
            new Sensor()
            {
                Area = SensorArea.B4,
            },
            new Sensor()
            {
                Area = SensorArea.B5,
            },
            new Sensor()
            {
                Area = SensorArea.B6,
            },
            new Sensor()
            {
                Area = SensorArea.B7,
            },
            new Sensor()
            {
                Area = SensorArea.B8,
            },
            new Sensor()
            {
                Area = SensorArea.C,
            },
            new Sensor()
            {
                Area = SensorArea.D1,
            },
            new Sensor()
            {
                Area = SensorArea.D2,
            },
            new Sensor()
            {
                Area = SensorArea.D3,
            },
            new Sensor()
            {
                Area = SensorArea.D4,
            },
            new Sensor()
            {
                Area = SensorArea.D5,
            },
            new Sensor()
            {
                Area = SensorArea.D6,
            },
            new Sensor()
            {
                Area = SensorArea.D7,
            },
            new Sensor()
            {
                Area = SensorArea.D8,
            },
            new Sensor()
            {
                Area = SensorArea.E1,
            },
            new Sensor()
            {
                Area = SensorArea.E2,
            },
            new Sensor()
            {
                Area = SensorArea.E3,
            },
            new Sensor()
            {
                Area = SensorArea.E4,
            },
            new Sensor()
            {
                Area = SensorArea.E5,
            },
            new Sensor()
            {
                Area = SensorArea.E6,
            },
            new Sensor()
            {
                Area = SensorArea.E7,
            },
            new Sensor()
            {
                Area = SensorArea.E8,
            },
        };
        readonly static TimeSpan[] _sensorLastTriggerTimes = new TimeSpan[33];
        //The serial port will report the status of 35 zones, but there are actually only 34 zones.
        readonly static Memory<bool> _sensorStates = new bool[35];
        readonly static SwitchStatus[] _sensorStatusInPreviousFrame = new SwitchStatus[33];
        readonly static SwitchStatus[] _sensorStatusInThisFrame = new SwitchStatus[33];
        readonly static InputControlState[] _sensorControlStates = new InputControlState[33];
        static bool _isInited = false;
        static bool _isBtnDebounceEnabled = false;
        static bool _isSensorDebounceEnabled = false;
        static bool _isSensorRendererEnabled = false;

        static IReadOnlyDictionary<int, int> _instanceID2SensorIndexMappingTable = new Dictionary<int, int>();

#if GODOT
        /// <summary>Initializes the shared controls against the converted input hierarchy.</summary>
        /// <param name="root">The Unity sensor colliders exported under IOManager.</param>
        internal static void Init(Godot.Node root)
#else
        internal static void Init(IReadOnlyDictionary<int, int> instanceID2SensorIndexMappingTable)
#endif
        {
            if(_isInited)
            {
                return;
            }
            MajDebug.LogInfo("[InputManager]Start initialization");
            _isInited = true;
            MajDebug.LogDebug("[InputManager]Reading config from game settings");
            _isSensorRendererEnabled = MajEnv.UserSettings.Display.DisplaySensor;
#if UNITY_STANDALONE
            _btnDebounceThresholdMs = TimeSpan.FromMilliseconds(MajEnv.SystemSettings.IO.InputDevice.ButtonRing.DebounceThresholdMs);
            _sensorDebounceThresholdMs = TimeSpan.FromMilliseconds(MajEnv.SystemSettings.IO.InputDevice.TouchPanel.DebounceThresholdMs);
            _isBtnDebounceEnabled = MajEnv.SystemSettings.IO.InputDevice.ButtonRing.Debounce;
            _isSensorDebounceEnabled = MajEnv.SystemSettings.IO.InputDevice.TouchPanel.Debounce;
#else
            _btnDebounceThresholdMs = TimeSpan.Zero;
            _sensorDebounceThresholdMs = TimeSpan.Zero;
            _isBtnDebounceEnabled = false;
            _isSensorDebounceEnabled = false;
#endif
            for (var i = 0; i < 33; i++)
            {
                if (i.InRange(0, 7))
                {
                    _btnLastTriggerTimes[i] = TimeSpan.Zero;
                }
                _sensorLastTriggerTimes[i] = TimeSpan.Zero;
            }
#if GODOT
            ScreenTouchMapper.Init(root.GetMeta("sensor_runs").AsInt32Array());
#else
            _instanceID2SensorIndexMappingTable = instanceID2SensorIndexMappingTable;
            ScreenTouchMapper.Init(instanceID2SensorIndexMappingTable);
            GameManager.OnAppQuit += OnApplicationQuit;
#endif
            GameDeviceManager.Init();
#if UNITY_STANDALONE || UNITY_ANDROID || UNITY_IOS || GODOT_ANDROID || GODOT_IOS
            ButtonRing.Init();
#endif
#if UNITY_STANDALONE
            TouchPanel.Init();
#endif
            MajDebug.LogInfo("[InputManager]Initialization completed");
        }
        internal static void OnFixedUpdate()
        {
            //_updateIOListener();
        }
        /// <summary>Samples all input devices, updates held states, and publishes this frame's gameplay clicks.</summary>
        internal static void OnPreUpdate()
        {
#if !GODOT
            using (UnityProfiler.Create("InputManager.OnPreUpdate"))
#endif
            {
                UiInputFrameClock.OnSamplingStarted();
                TouchRadiusFrame.Begin(MajEnv.UserSettings.Display.TouchRadiusDisplay);
                s_uiBuffer.Invalidate();
                _publishedUiFrame = default;
                var inputGeneration = _uiInputGeneration;
                s_clickFrame.Clear();
                var frame = s_clickFrame.AsReadOnly();
                var buttons = _buttons.Span;
                var sensors = _sensors.Span;
                Span<SwitchStatus> buttonStates = stackalloc SwitchStatus[12];
                Span<SwitchStatus> sensorStates = stackalloc SwitchStatus[34];
                Span<long> buttonPressTicks = stackalloc long[12];
                Span<long> sensorPressTicks = stackalloc long[34];
                var devicesSampled = false;

                try
                {
#if !GODOT
                    InputSystem.Update();
                    // Pair the clocks before touchscreen devices sample their time-stamped input.
                    InputClock.Calibrate(Time.realtimeSinceStartupAsDouble);
#endif
                    ScreenTouchMapper.OnPreUpdate();
                    GameDeviceManager.OnPreUpdate();
                    ButtonRing.OnPreUpdate();
#if UNITY_STANDALONE
                    TouchPanel.OnPreUpdate();
#endif
                    UpdatePointerInput(buttonStates, buttonPressTicks, sensorStates, sensorPressTicks);
#if GODOT
                    GodotPlayer.PlayerSession.Instance.Controls.MergeEvents(buttonStates, buttonPressTicks, sensorStates, sensorPressTicks);
#endif
                    UpdateButtonState(buttonStates, buttonPressTicks);
                    UpdateSensorState(sensorStates, sensorPressTicks);
                    devicesSampled = true;
                }
                catch (Exception e)
                {
                    MajDebug.LogException(e);
                }

                for (var i = 0; i < buttons.Length; i++)
                {
                    _btnStatusInPreviousFrame[i] = _btnStatusInThisFrame[i];
                    _btnStatusInThisFrame[i] = buttons[i].State;
                }
                for (var i = 0; i < sensors.Length; i++)
                {
                    _sensorStatusInPreviousFrame[i] = _sensorStatusInThisFrame[i];
                    _sensorStatusInThisFrame[i] = sensors[i].State;
                }
                UpdateControlStates(MajTimeline.UnscaledDeltaTime);

                // A scene switch during input event dispatch invalidates this update's clicks and UI frame.
                if (devicesSampled && inputGeneration == _uiInputGeneration && frame.IsSameFrame(s_clickFrame.AsReadOnly()))
                {
                    UpdateGameplayClicks(buttonPressTicks, sensorPressTicks);
                    _publishedClicks = frame;
                    PublishCurrentUiInputFrame();
                }
            }
        }
        /// <summary>Publishes the current timeline frame and reset generation as the UI input frame.</summary>
        internal static void PublishCurrentUiInputFrame()
        {
            var previous = GetRawMask(_btnStatusInPreviousFrame, _sensorStatusInPreviousFrame);
            var current = GetRawMask(_btnStatusInThisFrame, _sensorStatusInThisFrame);
            _publishedUiFrame = s_uiBuffer.Publish(MajTimeline.FrameCount, _uiInputGeneration,
                _buttonControlStates, _sensorControlStates, previous, current);
            UiInputFrameClock.OnInputFramePublished(_publishedUiFrame);
        }

        /// <summary>Packs physical buttons and logical sensors into one mask in cabinet order.</summary>
        /// <param name="buttons">The raw button statuses.</param>
        /// <param name="sensors">The raw sensor statuses.</param>
        /// <returns>The global mask of active controls.</returns>
        private static ulong GetRawMask(ReadOnlySpan<SwitchStatus> buttons, ReadOnlySpan<SwitchStatus> sensors)
        {
            var mask = 0UL;
            for (var i = 0; i < buttons.Length; i++)
            {
                if (buttons[i] == SwitchStatus.On)
                {
                    mask |= 1UL << i;
                }
            }
            for (var i = 0; i < sensors.Length; i++)
            {
                if (sensors[i] == SwitchStatus.On)
                {
                    mask |= 1UL << (UiInputSource.ButtonCount + i);
                }
            }
            return mask;
        }
        /// <summary>Updates the held, click and release state machines of every button and sensor.</summary>
        /// <param name="deltaTime">The frame duration used for delayed pulses.</param>
        internal static void UpdateControlStates(float deltaTime)
        {
            for (var i = 0; i < _buttonControlStates.Length; i++)
            {
                UpdateControlState(
                    ref _buttonControlStates[i],
                    _btnStatusInPreviousFrame[i],
                    _btnStatusInThisFrame[i],
                    deltaTime);
            }

            for (var i = 0; i < _sensorControlStates.Length; i++)
            {
                UpdateControlState(
                    ref _sensorControlStates[i],
                    _sensorStatusInPreviousFrame[i],
                    _sensorStatusInThisFrame[i],
                    deltaTime);
            }
        }
        internal static void ResetUIInputForSceneChange()
        {
            _uiInputGeneration++;
            if (_uiInputGeneration == 0)
            {
                _uiInputGeneration = 1;
            }
            s_uiBuffer.Invalidate();
            _publishedUiFrame = default;
            UiInputFrameClock.OnSceneReset();
            s_clickFrame.Clear();
            _publishedClicks = default;
            for (var i = 0; i < _buttonControlStates.Length; i++)
            {
                _buttonControlStates[i].ResetForSceneChange(
                    _btnStatusInThisFrame[i] == SwitchStatus.On);
            }

            for (var i = 0; i < _sensorControlStates.Length; i++)
            {
                _sensorControlStates[i].ResetForSceneChange(
                    _sensorStatusInThisFrame[i] == SwitchStatus.On);
            }
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void UpdateControlState(
            ref InputControlState state,
            SwitchStatus previousStatus,
            SwitchStatus currentStatus,
            float deltaTime)
        {
            var isPressed = currentStatus == SwitchStatus.On;
            state.Update(
                isPressed,
                previousStatus == SwitchStatus.Off && isPressed,
                previousStatus == SwitchStatus.On && !isPressed,
                deltaTime);
        }
        public static void BindAnyArea(EventHandler<InputEventArgs> checker) => OnAnyAreaTrigger += checker;
        public static void BindArea(EventHandler<InputEventArgs> checker, ButtonZone sType)
        {
            var sensor = GetSensor(sType.ToSensorArea());
            var button = GetButton(sType);
            if (sensor == null || button is null)
            {
                throw new Exception($"{sType} Sensor or Button not found.");
            }

            sensor.AddSubscriber(checker);
            button.AddSubscriber(checker);
        }
        public static void UnbindAnyArea(EventHandler<InputEventArgs> checker) => OnAnyAreaTrigger -= checker;
        public static void UnbindArea(EventHandler<InputEventArgs> checker, ButtonZone sType)
        {
            var sensor = GetSensor(sType.ToSensorArea());
            var button = GetButton(sType);
            if (sensor is null || button is null)
            {
                throw new Exception($"{sType} Sensor or Button not found.");
            }

            sensor.RemoveSubscriber(checker);
            button.RemoveSubscriber(checker);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool CheckAreaStatus(ButtonZone sType, SwitchStatus targetStatus)
        {
            return CheckSensorStatus(sType.ToSensorArea(),targetStatus) || CheckButtonStatus(sType, targetStatus);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool CheckSensorStatus(SensorArea target, SwitchStatus targetStatus)
        {
            ThrowIfSensorIndexOutOfRange(target);

            var sensor = _sensors.Span[(int)target];
            if (sensor is null)
                throw new Exception($"{target} Sensor or Button not found.");

            return sensor.State == targetStatus;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool CheckButtonStatus(ButtonZone target, SwitchStatus targetStatus)
        {
            ThrowIfButtonIndexOutOfRange(target);
            var button = GetButton(target);

            if (button is null)
                throw new Exception($"{target} Button not found.");

            return button.State == targetStatus;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool CheckButtonStatusInThisFrame(ButtonZone target, SwitchStatus targetStatus)
        {
            ThrowIfButtonIndexOutOfRange(target);
            var index = GetButtonIndex(target);

            return _btnStatusInThisFrame[index] == targetStatus;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool CheckButtonStatusInPreviousFrame(ButtonZone target, SwitchStatus targetStatus)
        {
            ThrowIfButtonIndexOutOfRange(target);
            var index = GetButtonIndex(target);

            return _btnStatusInPreviousFrame[index] == targetStatus;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static SwitchStatus GetButtonStatusInThisFrame(ButtonZone target)
        {
            ThrowIfButtonIndexOutOfRange(target);
            var index = GetButtonIndex(target);

            return _btnStatusInThisFrame[index];
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static SwitchStatus GetButtonStatusInPreviousFrame(ButtonZone target)
        {
            ThrowIfButtonIndexOutOfRange(target);
            var index = GetButtonIndex(target);

            return _btnStatusInPreviousFrame[index];
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsButtonClickedInThisFrame(ButtonZone target)
        {
            ThrowIfButtonIndexOutOfRange(target);
            var index = GetButtonIndex(target);

            return _btnStatusInPreviousFrame[index] == SwitchStatus.Off &&
                   _btnStatusInThisFrame[index] == SwitchStatus.On;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsButtonClickedInThisFrame_OR(params ButtonZone[] targets)
        {
            return IsButtonClickedInThisFrame_OR(targets.AsSpan());
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsButtonClickedInThisFrame_OR(ReadOnlySpan<ButtonZone> targets)
        {
            foreach (var target in targets)
            {
                ThrowIfButtonIndexOutOfRange(target);
                var index = GetButtonIndex(target);

                var result = _btnStatusInPreviousFrame[index] == SwitchStatus.Off &&
                             _btnStatusInThisFrame[index] == SwitchStatus.On;
                if (result)
                {
                    return true;
                }
            }
            return false;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsButtonClickedInThisFrame_AND(params ButtonZone[] targets)
        {
            return IsButtonClickedInThisFrame_AND(targets.AsSpan());
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsButtonClickedInThisFrame_AND(ReadOnlySpan<ButtonZone> targets)
        {
            foreach (var target in targets)
            {
                ThrowIfButtonIndexOutOfRange(target);
                var index = GetButtonIndex(target);

                var result = _btnStatusInPreviousFrame[index] == SwitchStatus.Off &&
                             _btnStatusInThisFrame[index] == SwitchStatus.On;
                if (!result)
                {
                    return false;
                }
            }
            return true;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool CheckSensorStatusInThisFrame(SensorArea target, SwitchStatus targetStatus)
        {
            ThrowIfSensorIndexOutOfRange(target);
            var index = (int)target;

            return _sensorStatusInThisFrame[index] == targetStatus;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool CheckSensorStatusInPreviousFrame(SensorArea target, SwitchStatus targetStatus)
        {
            ThrowIfSensorIndexOutOfRange(target);
            var index = (int)target;

            return _sensorStatusInPreviousFrame[index] == targetStatus;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static SwitchStatus GetSensorStatusInThisFrame(SensorArea target)
        {
            ThrowIfSensorIndexOutOfRange(target);
            var index = (int)target;

            return _sensorStatusInThisFrame[index];
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static SwitchStatus GetSensorStatusInPreviousFrame(SensorArea target)
        {
            ThrowIfSensorIndexOutOfRange(target);
            var index = (int)target;

            return _sensorStatusInPreviousFrame[index];
        }
        public static SensorArea GetSensorAreaFromInstanceID(int instanceID)
        {
            if(_instanceID2SensorIndexMappingTable.TryGetValue(instanceID,out var index))
            {
                switch(index)
                {
                    case 0:
                    case 1:
                    case 2:
                    case 3:
                    case 4:
                    case 5:
                    case 6:
                    case 7:
                    case 8:
                    case 9:
                    case 10:
                    case 11:
                    case 12:
                    case 13:
                    case 14:
                    case 15:
                    case 16:
                        return (SensorArea)index;
                    case 17:
                        return SensorArea.C;
                    case 18:
                    case 19:
                    case 20:
                    case 21:
                    case 22:
                    case 23:
                    case 24:
                    case 25:
                    case 26:
                    case 27:
                    case 28:
                    case 29:
                    case 30:
                    case 31:
                    case 32:
                    case 33:
                        return (SensorArea)(index - 1);
                    default:
                        throw new ArgumentOutOfRangeException();
                }
            }
            throw new InvalidOperationException();
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsSensorClickedUpInThisFrame(SensorArea target)
        {
            //when a sensor is pressed and released
            ThrowIfSensorIndexOutOfRange(target);
            var index = (int)target;

            return _sensorStatusInPreviousFrame[index] == SwitchStatus.On &&
                   _sensorStatusInThisFrame[index] == SwitchStatus.Off;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsSensorClickedInThisFrame(SensorArea target)
        {
            ThrowIfSensorIndexOutOfRange(target);
            var index = (int)target;

            return _sensorStatusInPreviousFrame[index] == SwitchStatus.Off &&
                   _sensorStatusInThisFrame[index] == SwitchStatus.On;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsSensorClickedInThisFrame_OR(params SensorArea[] targets)
        {
            return IsSensorClickedInThisFrame_OR(targets.AsSpan());
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsSensorClickedInThisFrame_OR(ReadOnlySpan<SensorArea> targets)
        {
            foreach (var target in targets)
            {
                ThrowIfSensorIndexOutOfRange(target);
                var index = (int)target;

                var result = _sensorStatusInPreviousFrame[index] == SwitchStatus.Off &&
                             _sensorStatusInThisFrame[index] == SwitchStatus.On;
                if (result)
                {
                    return true;
                }
            }
            return false;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsSensorClickedInThisFrame_AND(params SensorArea[] targets)
        {
            return IsSensorClickedInThisFrame_AND(targets.AsSpan());
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsSensorClickedInThisFrame_AND(ReadOnlySpan<SensorArea> targets)
        {
            foreach (var target in targets)
            {
                ThrowIfSensorIndexOutOfRange(target);
                var index = (int)target;

                var result = _sensorStatusInPreviousFrame[index] == SwitchStatus.Off &&
                             _sensorStatusInThisFrame[index] == SwitchStatus.On;
                if (!result)
                {
                    return false;
                }
            }
            return true;
        }
        static Button[] CreateButtons()
        {
            var bindings = KeyboardHelper.ButtonBindings;
            var buttons = new Button[bindings.Length];
            for (var i = 0; i < bindings.Length; i++)
                buttons[i] = new Button(bindings[i], (ButtonZone)i);
            return buttons;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Button? GetButton(ButtonZone zone)
        {
            var buttons = _buttons.Span;
            ThrowIfButtonIndexOutOfRange(zone);

            return buttons[(int)zone];
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ReadOnlyMemory<Button> GetButtons()
        {
            return _buttons;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Sensor GetSensor(SensorArea target)
        {
            return _sensors.Span[(int)target];
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ReadOnlyMemory<Sensor> GetSensors()
        {
            return _sensors;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ClearAllSubscriber()
        {
            foreach(var sensor in _sensors.Span)
                sensor.ClearSubscriber();
            foreach(var button in _buttons.Span)
                button.ClearSubscriber();
            OnAnyAreaTrigger = null;
        }
#if !GODOT
        static void OnApplicationQuit(object? sender, EventArgs? e)
        {
            ScreenTouchMapper.Dispose();
            GameManager.OnAppQuit -= OnApplicationQuit;
        }
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void PushEvent(InputEventArgs args)
        {
            if (OnAnyAreaTrigger is not null)
                OnAnyAreaTrigger(null, args);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ReadOnlyMemory<bool> GetTouchPanelRawData() => _sensorStates;
        /// <summary>
        /// Used to check whether the device activation is caused by abnormal jitter
        /// </summary>
        /// <param name="zone"></param>
        /// <returns>
        /// If the trigger interval is lower than the debounce threshold, returns <see cref="bool">true</see>, otherwise <see cref="bool">false</see>
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool JitterDetect(SensorArea zone, TimeSpan now)
        {
            var index = (int)zone;
            TimeSpan lastTriggerTime = _sensorLastTriggerTimes[index];
            TimeSpan debounceTime = _sensorDebounceThresholdMs;

            var diff = now - lastTriggerTime;
            if (diff < debounceTime)
            {
                MajDebug.LogInfo($"[Debounce] Received sensor response\nZone: {zone}\nInterval: {diff.Milliseconds}ms");
                return true;
            }
            return false;
        }
        /// <summary>
        /// Used to check whether the device activation is caused by abnormal jitter
        /// </summary>
        /// <param name="zone"></param>
        /// <returns>
        /// If the trigger interval is lower than the debounce threshold, returns <see cref="bool">true</see>, otherwise <see cref="bool">false</see>
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool JitterDetect(ButtonZone zone, TimeSpan now)
        {
            var index = (int)zone;
            TimeSpan lastTriggerTime = _btnLastTriggerTimes[index];
            TimeSpan debounceTime = _btnDebounceThresholdMs;

            var diff = now - lastTriggerTime;
            if (diff < debounceTime)
            {
                MajDebug.LogInfo($"[Debounce] Received button response\nZone: {zone}\nInterval: {diff.Milliseconds}ms");
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static long Earliest(long left, long right)
        {
            if (left == 0)
            {
                return right;
            }
            if (right == 0)
            {
                return left;
            }
            return Math.Min(left, right);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void ThrowIfButtonIndexOutOfRange(ButtonZone target)
        {
            if (target > ButtonZone.P2 || target < ButtonZone.A1)
            {
                throw new ArgumentOutOfRangeException("Button index cannot greater than A8");
            }
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void ThrowIfSensorIndexOutOfRange(SensorArea area)
        {
            if (area < SensorArea.A1 || area > SensorArea.E8)
                throw new ArgumentOutOfRangeException();
        }
        static int GetButtonIndex(ButtonZone area)
        {
            return (int)area;
        }

    }
}
