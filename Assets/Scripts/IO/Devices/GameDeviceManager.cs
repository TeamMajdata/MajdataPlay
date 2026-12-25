using System;
using System.Collections.Generic;
using MajdataPlay.Settings;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Owns input and output devices; capabilities may refer to the same instance.</summary>
    internal static class GameDeviceManager
    {
        static bool _initialized;
        static readonly List<IGameDevice> _devices = new List<IGameDevice>();
        public static IButtonRingDevice? ButtonRing { get; private set; }
        public static ITouchPanelDevice? TouchPanel { get; private set; }
        public static ILedDevice? LedDevice { get; private set; }
        public static ScreenTouchPanelDevice ScreenTouchPanel { get; } = new ScreenTouchPanelDevice();
        public static MouseTouchPanelDevice MouseTouchPanel { get; } = new MouseTouchPanelDevice();

        public static void Init()
        {
            if (_initialized)
            {
                return;
            }
            _initialized = true;
#if GODOT
            if (GodotPlayer.PlayerSession.Instance is { UseCabinetDevices: false })
            {
#if UNITY_STANDALONE
                ButtonRing = new KeyboardButtonRingDevice();
                Register(ButtonRing);
#endif
                Register(ScreenTouchPanel);
                Register(MouseTouchPanel);
                return;
            }
#endif
#if UNITY_STANDALONE
            var input = MajEnv.SystemSettings.IO.InputDevice;
            var output = MajEnv.SystemSettings.IO.OutputDevice;
            var manufacturer = IODetector.DeviceManufacturer;
            if (manufacturer == DeviceManufacturerOption.Dao)
            {
                if (input.ButtonRing.Enable || input.TouchPanel.Enable || output.Led.Enable)
                {
                    var device = new DaoCompositeDevice(output.Led.Enable);
                    if (input.ButtonRing.Enable)
                    {
                        ButtonRing = device;
                    }
                    if (input.TouchPanel.Enable)
                    {
                        TouchPanel = device;
                    }
                    if (output.Led.Enable)
                    {
                        LedDevice = device;
                    }
                }
            }
#if UNITY_STANDALONE_WIN
            else if (manufacturer == DeviceManufacturerOption.NPro)
            {
                // NPro 的一个 GAME 管道同时提供外键、触摸与灯板，三个能力共用同一个实例。
                if (input.ButtonRing.Enable || input.TouchPanel.Enable || output.Led.Enable)
                {
                    var device = new NproDevice(output.Led.Enable);
                    if (input.ButtonRing.Enable)
                    {
                        ButtonRing = device;
                    }
                    if (input.TouchPanel.Enable)
                    {
                        TouchPanel = device;
                    }
                    if (output.Led.Enable)
                    {
                        LedDevice = device;
                    }
                }
            }
#endif
            else
            {
                if (input.ButtonRing.Enable)
                {
                    switch (manufacturer)
                    {
                        case DeviceManufacturerOption.General:
                        case DeviceManufacturerOption.Nov:
                            var useKeyboard = IODetector.ButtonRingDevice == ButtonRingDeviceOption.Keyboard;
                            ButtonRing = useKeyboard ? new KeyboardButtonRingDevice() : new RosenButtonRingDevice();
                            break;
                        case DeviceManufacturerOption.Yuan: ButtonRing = new YuanButtonRingDevice(); break;
                        case DeviceManufacturerOption.Pipe: ButtonRing = new PipeButtonRingDevice(); break;
                    }
                }
                if (input.TouchPanel.Enable)
                {
                    switch (manufacturer)
                    {
                        case DeviceManufacturerOption.General:
                        case DeviceManufacturerOption.Yuan: TouchPanel = new RosenTouchPanelDevice(); break;
                        case DeviceManufacturerOption.Pipe: TouchPanel = new PipeTouchPanelDevice(); break;
#if UNITY_STANDALONE_WIN
                        case DeviceManufacturerOption.Nov: TouchPanel = new ExclusiveTouchHost(); break;
#endif
                    }
                }
                if (output.Led.Enable)
                {
                    switch (manufacturer)
                    {
                        case DeviceManufacturerOption.General:
                        case DeviceManufacturerOption.Yuan:
                        case DeviceManufacturerOption.Nov: LedDevice = new RosenLedDevice(); break;
                        case DeviceManufacturerOption.Pipe: LedDevice = new PipeLedDevice(); break;
                    }
                }
            }
#elif UNITY_ANDROID || UNITY_IOS || GODOT_ANDROID || GODOT_IOS
            switch (MajEnv.SystemSettings.IO.InputDevice.ExternalButtonRing)
            {
                case MobileExternalButtonRingOption.Keyboard:
#if UNITY_ANDROID || GODOT_ANDROID
                    ButtonRing = new AndroidKeyboardButtonRingDevice();
#else
                    ButtonRing = new IOSKeyboardButtonRingDevice();
#endif
                    break;
                case MobileExternalButtonRingOption.Gamepad:
                    ButtonRing = new GamepadButtonRingDevice();
                    break;
            }
#endif
            Register(ButtonRing);
            Register(TouchPanel);
            Register(LedDevice);
            Register(ScreenTouchPanel);
            Register(MouseTouchPanel);
#if UNITY_STANDALONE
            foreach (var device in _devices)
            {
                if (device is IODevice io)
                {
                    io.Start();
                }
            }
#endif
        }

#if GODOT
        /// <summary>Releases each shared device once when the engine exits.</summary>
        internal static void Shutdown()
        {
            foreach (var device in _devices)
            {
                if (device is IDisposable resource)
                {
                    resource.Dispose();
                }
            }
            _devices.Clear();
            ButtonRing = null;
            TouchPanel = null;
            LedDevice = null;
            _initialized = false;
        }
#endif
        static void Register(IGameDevice? device)
        {
            if (device == null)
            {
                return;
            }
            foreach (var registered in _devices)
            {
                if (ReferenceEquals(registered, device))
                {
                    return;
                }
            }
            _devices.Add(device);
        }

        public static void OnPreUpdate()
        {
            // Snapshot each device once even when several facades consume it.
            foreach (var device in _devices)
            {
                device.OnPreUpdate();
            }
        }

    }
}
