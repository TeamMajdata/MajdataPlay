#nullable enable
using Godot;
using System;
using System.Collections.Generic;

namespace MajdataPlay.IO
{
    /// <summary>Publishes Godot button and pointer events to the shared cabinet input state machines.</summary>
    internal sealed class GodotInput
    {
        /// <summary>Button contacts separated by keyboard and gamepad device.</summary>
        private readonly Dictionary<long, ulong> _contacts = new();

        /// <summary>World points that remain pressed at the next device snapshot.</summary>
        private readonly Dictionary<int, Vector4> _positions = new();

        /// <summary>Contacts claimed by a converted UI button until their release.</summary>
        private readonly HashSet<int> _guiContacts = new();

        /// <summary>Contact beginnings accumulated between engine frames.</summary>
        private readonly Dictionary<int, (Vector4 Position, long Ticks)> _began = new();

        /// <summary>Latest held mouse position, sampled separately by the source mouse device.</summary>
        private Vector4? _mouse;

        /// <summary>Gets whether a native mouse press remains held.</summary>
        internal bool HasMouse => _mouse.HasValue;

        /// <summary>Gets whether the original pointer policy should suppress the mouse this frame.</summary>
        internal bool HasScreenTouches => _positions.Count != 0 || _guiContacts.Count > (_guiContacts.Contains(-1) ? 1 : 0);

        /// <summary>First physical key transition time per source.</summary>
        private readonly long[] _pressTicks = new long[UiInputSource.SourceCount];

        /// <summary>Current state and short presses not yet merged into a sample.</summary>
        private ulong _held, _pressed;

        /// <summary>Restores the original settings for the scene's touch geometry.</summary>
        /// <param name="scene">Scene receiving the next input events.</param>
        /// <param name="top">Bounds of the secondary display in input-plane units.</param>
        internal static void Configure(MajScenes scene, Vector4 top)
        {
            var game = scene is MajScenes.Game or MajScenes.View;
            var menu = scene is MajScenes.List or MajScenes.TotalResult or MajScenes.Result
                or MajScenes.Practice or MajScenes.SortFind or MajScenes.Setting;
            ScreenTouchMapper.SubScreenEdge = top;
            ScreenTouchMapper.TouchButtonRingEdge = menu ? 4.8f : 5.4f;
            ScreenTouchMapper.UseOuterTouchAsSensor = game && MajEnv.UserSettings.Game.ButtonRingForTouch;
            ScreenTouchMapper.UseGameplayTouchEnhancementFeatures = game;
            ScreenTouchMapper.Override_TouchSimulationRadius = game ? null : 0.1f;
            ScreenTouchMapper.Override_TouchAAreaExtraRadius = game ? null : 0;
            ScreenTouchMapper.Override_TouchBAreaExtraRadius = game ? null : 0;
            ScreenTouchMapper.Override_TouchCAreaExtraRadius = game ? null : 0;
            ScreenTouchMapper.Override_TouchDAreaExtraRadius = game ? null : 0;
            ScreenTouchMapper.Override_TouchEAreaExtraRadius = game ? null : 0;
            ScreenTouchMapper.OnPreUpdate();
        }

        /// <summary>Removes a GUI press before it can also reach the physical sensor under that control.</summary>
        /// <param name="id">The touch index, or -1 for a physical mouse.</param>
        internal void CapturePointer(int id)
        {
            if (id == -1)
            {
                _mouse = null;
            }
            _positions.Remove(id);
            _began.Remove(id);
            _guiContacts.Add(id);
        }

        /// <summary>Feeds a touch or mouse event through the original pointer history and sample map.</summary>
        /// <param name="id">The finger index, or -1 for the mouse.</param>
        /// <param name="world">The world position, or null for a release.</param>
        internal void Pointer(int id, Vector2? world)
        {
            if (world is { } point)
            {
                if (_guiContacts.Contains(id))
                {
                    return;
                }
                var position = new Vector4(point.X, point.Y, -10, 0);
                if (id == -1)
                {
                    _mouse = position;
                    return;
                }
                if (!_positions.ContainsKey(id))
                {
                    _began[id] = (position, InputClock.Now);
                }
                _positions[id] = position;
            }
            else
            {
                _guiContacts.Remove(id);
                if (id == -1)
                {
                    _mouse = null;
                    return;
                }
                _positions.Remove(id);
            }
        }

        /// <summary>Supplies the current mouse sample using the original device identifier and undated click policy.</summary>
        /// <param name="state">Active frame of the shared mouse panel.</param>
        internal void SampleMouse(PointerInputState state)
        {
            if (_mouse is { } position)
            {
                state.AddPointer(1, position, 0, false, 0);
            }
        }

        /// <summary>Projects touch events, including taps completed between frames, into the source device.</summary>
        /// <param name="state">Active frame of the shared touch panel.</param>
        internal void SampleTouches(PointerInputState state)
        {
            var stamp = InputClock.Now;
            foreach (var (id, start) in _began)
            {
                if (!_positions.ContainsKey(id))
                {
                    state.AddPointer(id, start.Position, 0, true, start.Ticks);
                }
            }
            foreach (var (id, position) in _positions)
            {
                var ticks = _began.TryGetValue(id, out var start) ? start.Ticks : stamp;
                // The engine supplies a screen coordinate without the hardware contact radius.
                state.AddPointer(id, position, 0, false, ticks);
            }
            _began.Clear();
        }

        /// <summary>Merges translated keys into the physical sampling buffers before debounce.</summary>
        /// <param name="buttons">Twelve physical button states.</param>
        /// <param name="buttonTicks">Button transition times.</param>
        /// <param name="sensors">The unmerged sensor layout with separate center halves.</param>
        /// <param name="sensorTicks">Sensor transition times.</param>
        internal void MergeEvents(Span<SwitchStatus> buttons, Span<long> buttonTicks,
            Span<SwitchStatus> sensors, Span<long> sensorTicks)
        {
            for (var bits = _held | _pressed; bits != 0; bits &= bits - 1)
            {
                var index = System.Numerics.BitOperations.TrailingZeroCount(bits);
                var button = index < UiInputSource.ButtonCount;
                var channel = button ? index : index - UiInputSource.ButtonCount;
                if (!button && channel > (int)SensorArea.C)
                {
                    channel++;
                }
                var states = button ? buttons : sensors;
                var ticks = button ? buttonTicks : sensorTicks;
                states[channel] = SwitchStatus.On;
                if (ticks[channel] == 0 || (_pressTicks[index] > 0 && _pressTicks[index] < ticks[channel]))
                {
                    ticks[channel] = _pressTicks[index];
                }
            }
            _pressed = 0;
            Array.Clear(_pressTicks);
        }

#if GODOT_ANDROID || GODOT_IOS
        /// <summary>Gets the most recently used controller for the configured external ring.</summary>
        internal int CurrentJoypad { get; private set; } = -1;
#endif

        /// <summary>Maps one gamepad button using KeyboardHelper's physical bindings.</summary>
        /// <param name="input">Button press or release from a connected gamepad.</param>
        internal void Joypad(InputEventJoypadButton input)
        {
#if GODOT_ANDROID || GODOT_IOS
            CurrentJoypad = input.Device;
#else
            var bindings = KeyboardHelper.ButtonBindings;
            for (var i = 0; i < bindings.Length; i++)
            {
                if (input.ButtonIndex == KeyboardHelper.ToGamepadButton(bindings[i]))
                {
                    var id = JoypadContact(input.Device, i);
                    SetContact(id, input.Pressed ? UiInputSource.From((ButtonZone)i).Bit : 0);
                    return;
                }
            }
#endif
        }

        /// <summary>Releases disconnected gamepads while keeping other current devices pressed.</summary>
        /// <param name="device">The gamepad device identifier.</param>
        /// <param name="connected">Whether this is a connection event.</param>
        internal void OnJoyConnectionChanged(long device, bool connected)
        {
#if GODOT_ANDROID || GODOT_IOS
            if (connected)
            {
                CurrentJoypad = (int)device;
            }
            else if (CurrentJoypad == device)
            {
                CurrentJoypad = -1;
            }
#else
            if (connected)
            {
                return;
            }
            for (var i = 0; i < KeyboardHelper.ButtonBindings.Length; i++)
            {
                SetContact(JoypadContact(device, i), 0);
            }
#endif
        }

        /// <summary>Separates gamepad devices from pointer and keyboard contacts.</summary>
        /// <param name="device">Device identifier assigned by Godot.</param>
        /// <param name="index">Cabinet channel from the shared binding map.</param>
        /// <returns>The per-device contact identifier.</returns>
        private static long JoypadContact(long device, int index)
        {
            return 1 + device * UiInputSource.ButtonCount + index;
        }

        /// <summary>Maps keyboard events to the original ring bindings and desktop navigation keys.</summary>
        /// <param name="key">The incoming Godot key event.</param>
        /// <param name="scene">The scene interpreting the confirm key.</param>
        internal void KeyEvent(InputEventKey key, MajScenes scene)
        {
            var code = key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode;
            var id = -(long)code - 2;
            if (!key.Pressed)
            {
                ApplyRingKey(code, false);
                SetContact(id, 0);
                return;
            }
            if (key.Echo)
            {
                return;
            }
            var sensor = (scene, code) switch
            {
                (MajScenes.SortFind, Key.Up) => SensorArea.E4,
                (MajScenes.SortFind, Key.Down) => SensorArea.E6,
                (MajScenes.Setting, Key.Pageup) => SensorArea.B8,
                (MajScenes.Setting, Key.Pagedown) => SensorArea.B1,
                (MajScenes.Setting, Key.Up) => SensorArea.E4,
                (MajScenes.Setting, Key.Down) => SensorArea.E6,
                (MajScenes.List, Key.F) => SensorArea.B2,
                (MajScenes.List, Key.R) => SensorArea.C,
                (MajScenes.List, Key.Pageup) => SensorArea.B8,
                (MajScenes.List, Key.Pagedown) => SensorArea.B1,
                (MajScenes.Practice, Key.Left or Key.Z) => SensorArea.A6,
                (MajScenes.Practice, Key.Right or Key.D) => SensorArea.B5,
                (MajScenes.Practice, Key.Pageup or Key.A) => SensorArea.B4,
                (MajScenes.Practice, Key.Pagedown or Key.E) => SensorArea.A3,
                (MajScenes.Practice, Key.Up or Key.W) => SensorArea.B2,
                (MajScenes.Practice, Key.Down or Key.Q) => SensorArea.B7,
                _ => (SensorArea?)null
            };
            if (sensor.HasValue)
            {
                SetContact(id, UiInputSource.From(sensor.Value).Bit);
                return;
            }
            if (scene == MajScenes.SortFind && code != Key.Escape)
            {
                // Native LineEdit owns printable keys, caret movement, IME and submit.
                return;
            }
            if (ApplyRingKey(code, true))
            {
                return;
            }
            if (scene == MajScenes.Game)
            {
                return;
            }
            ButtonZone? button = code switch
            {
                Key.F3 when scene == MajScenes.List => ButtonZone.P1,
                Key.Left => ButtonZone.A6,
                Key.Right => ButtonZone.A3,
                Key.Up => ButtonZone.A1,
                Key.Down => ButtonZone.A8,
                Key.Escape => ButtonZone.A5,
                Key.Enter or Key.KpEnter or Key.Space when scene == MajScenes.Login => ButtonZone.A5,
                Key.Enter or Key.KpEnter or Key.Space => ButtonZone.A4,
                _ => null
            };
            if (button.HasValue)
            {
                SetContact(id, UiInputSource.From(button.Value).Bit);
            }
        }

        /// <summary>Feeds hardware keys into the same configured device as the original player.</summary>
        /// <param name="code">Physical key published by Godot.</param>
        /// <param name="pressed">True on key down.</param>
        /// <returns>Whether the key is assigned by the original keyboard binding table.</returns>
        private bool ApplyRingKey(Key code, bool pressed)
        {
            var bindings = KeyboardHelper.ButtonBindings;
            for (var i = 0; i < bindings.Length; i++)
            {
                var binding = bindings[i];
                if (KeyboardHelper.ToUnityKeyCode(binding) != code)
                {
                    continue;
                }
                KeyboardHelper.SetKeyDown(binding, pressed);
#if GODOT_PC
                if (GameDeviceManager.ButtonRing is KeyboardButtonRingDevice keyboard)
                {
                    keyboard.Sample();
                }
                else if (pressed)
                {
                    SetContact(-(long)code - 2, UiInputSource.From((ButtonZone)i).Bit);
                }
#endif
                return true;
            }
            return false;
        }

        /// <summary>Tracks overlapping sources without releasing a sensor still held by another finger.</summary>
        /// <param name="id">The source to change.</param>
        /// <param name="mask">The new controls activated by the source.</param>
        private void SetContact(long id, ulong mask)
        {
            if (mask == 0)
            {
                _contacts.Remove(id);
            }
            else
            {
                _contacts[id] = mask;
            }
            ulong next = 0;
            foreach (var source in _contacts.Values)
            {
                next |= source;
            }
            var pressed = next & ~_held;
            var ticks = InputClock.Now;
            for (var pending = pressed; pending != 0; pending &= pending - 1)
            {
                _pressTicks[System.Numerics.BitOperations.TrailingZeroCount(pending)] = ticks;
            }
            _pressed |= pressed;
            _held = next;
        }

        /// <summary>Ends host contacts and retires the previous scene's frame generation.</summary>
        internal void Reset()
        {
            KeyboardHelper.ReleaseAll();
#if GODOT_PC
            if (GameDeviceManager.ButtonRing is KeyboardButtonRingDevice keyboard)
            {
                keyboard.Reset();
            }
#endif
            _contacts.Clear();
            _guiContacts.Clear();
            _mouse = null;
            _positions.Clear();
            _began.Clear();
            Array.Clear(_pressTicks);
            _held = 0;
            _pressed = 0;
            InputManager.ResetUIInputForSceneChange();
        }
    }
}
