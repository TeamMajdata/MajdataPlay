#nullable enable
using Godot;
using System.Collections.Generic;

namespace MajdataPlay.IO
{
    /// <summary>Publishes Godot button and pointer events to the shared cabinet input state machines.</summary>
    internal sealed class GodotInput
    {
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

        /// <summary>Gets the hardware contact size, which the engine's touch events leave out.</summary>
        /// <param name="id">Finger index of the engine event.</param>
        /// <returns>The radius in view pixels, or zero where only the position is known.</returns>
        private static float GetContactRadius(int id)
        {
#if GODOT_ANDROID
            return GodotPlayer.Platform.Android.AndroidTouch.GetRadius(id);
#else
            return 0;
#endif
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
                    state.AddPointer(id, start.Position, GetContactRadius(id), true, start.Ticks);
                }
            }
            foreach (var (id, position) in _positions)
            {
                var ticks = _began.TryGetValue(id, out var start) ? start.Ticks : stamp;
                state.AddPointer(id, position, GetContactRadius(id), false, ticks);
            }
            _began.Clear();
        }

#if GODOT_ANDROID || GODOT_IOS
        /// <summary>Gets the most recently used controller for the configured external ring.</summary>
        internal int CurrentJoypad { get; private set; } = -1;

        /// <summary>Selects the gamepad sampled by the original external ring.</summary>
        /// <param name="input">Button press or release from a connected gamepad.</param>
        internal void Joypad(InputEventJoypadButton input)
        {
            CurrentJoypad = input.Device;
        }

        /// <summary>Follows the current gamepad across connections.</summary>
        /// <param name="device">The gamepad device identifier.</param>
        /// <param name="connected">Whether this is a connection event.</param>
        internal void OnJoyConnectionChanged(long device, bool connected)
        {
            if (connected)
            {
                CurrentJoypad = (int)device;
            }
            else if (CurrentJoypad == device)
            {
                CurrentJoypad = -1;
            }
        }
#endif

        /// <summary>Publishes a key to the original binding table read by the configured devices.</summary>
        /// <param name="key">The incoming Godot key event.</param>
        internal void KeyEvent(InputEventKey key)
        {
            if (key.Echo)
            {
                return;
            }
            var code = key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode;
            foreach (var binding in KeyboardHelper.ButtonBindings)
            {
                if (KeyboardHelper.ToUnityKeyCode(binding) != code)
                {
                    continue;
                }
                KeyboardHelper.SetKeyDown(binding, key.Pressed);
#if GODOT_PC
                // Other rings merge the function keys while reading their own reports.
                if (GameDeviceManager.ButtonRing is KeyboardButtonRingDevice keyboard)
                {
                    keyboard.Sample();
                }
#endif
                return;
            }
        }

        /// <summary>Releases every key and pointer of the host, as the Unity input system does without the focus.</summary>
        /// <remarks>The controllers see ordinary releases. The ring and touch hardware of a cabinet is not affected.</remarks>
        internal void ReleaseAll()
        {
            KeyboardHelper.ReleaseAll();
#if GODOT_PC
            if (GameDeviceManager.ButtonRing is KeyboardButtonRingDevice keyboard)
            {
                keyboard.Sample();
            }
#endif
            ClearPointers();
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
            ClearPointers();
            InputManager.ResetUIInputForSceneChange();
        }

        /// <summary>Forgets every held contact.</summary>
        private void ClearPointers()
        {
            _guiContacts.Clear();
            _mouse = null;
            _positions.Clear();
            _began.Clear();
        }
    }
}
