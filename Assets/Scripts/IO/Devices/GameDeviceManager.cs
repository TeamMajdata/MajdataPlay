using System;
using System.Collections.Generic;
using MajdataPlay.Diagnostics;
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
        /// <summary>Gets the active Android USB controller session, or null while the feature is off.</summary>
        public static AndroidUsbControllerDevice? AndroidUsbController { get; private set; }
        /// <summary>
        /// Gets the ring that replaces <see cref="ButtonRing"/> while the Android USB controller ring is unavailable,
        /// such as the configured mobile ring; null while no controller session is active.
        /// </summary>
        public static IButtonRingDevice? FallbackButtonRing { get; private set; }
        /// <summary>Gets a number that changes whenever a published capability is replaced, so consumers rebind.</summary>
        public static int Generation { get; private set; }

        /// <summary>The ring published before the controller session replaced it.</summary>
        static IButtonRingDevice? _ringBeforeController;
        /// <summary>The touch panel published before the controller session replaced it.</summary>
        static ITouchPanelDevice? _touchPanelBeforeController;
        /// <summary>The LED device published before the controller session replaced it.</summary>
        static ILedDevice? _ledBeforeController;

        public static void Init()
        {
            if (_initialized)
            {
                return;
            }
            _initialized = true;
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
                            ButtonRing = IODetector.ButtonRingDevice == ButtonRingDeviceOption.Keyboard
                                ? new KeyboardButtonRingDevice() : new RosenButtonRingDevice();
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
#elif UNITY_ANDROID || UNITY_IOS
            switch (MajEnv.SystemSettings.IO.InputDevice.ExternalButtonRing)
            {
                case MobileExternalButtonRingOption.Keyboard:
#if UNITY_ANDROID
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
            ApplyAndroidUsbControllerSetting();
        }

        /// <summary>
        /// Starts or stops the Android USB controller session to match
        /// <see cref="IOOptions.AndroidUsbControllerEnabled"/>. Only the Android player has a session; elsewhere this
        /// does nothing.
        /// </summary>
        internal static void ApplyAndroidUsbControllerSetting()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!_initialized)
            {
                return;
            }
            if (MajEnv.SystemSettings.IO.AndroidUsbControllerEnabled)
            {
                SetAndroidUsbController(new AndroidUsbBridgeTransport());
            }
            else
            {
                SetAndroidUsbController(null);
            }
#endif
        }

        /// <summary>
        /// Installs or removes the Android USB controller session. Installing registers the session once for ticking,
        /// publishes its ring, touch panel and LED views, and keeps the previously published ring as the fallback while
        /// the controller ring is unavailable. Removing stops the session and restores the previous capabilities.
        /// A request matching the current state changes nothing.
        /// </summary>
        /// <param name="transport">The Java session to install, or null to remove the active one.</param>
        /// <returns>The active session after the call, or null.</returns>
        internal static AndroidUsbControllerDevice? SetAndroidUsbController(IAndroidUsbControllerTransport? transport)
        {
            if (transport is not null && AndroidUsbController is null)
            {
                var controller = new AndroidUsbControllerDevice(transport);
                _ringBeforeController = ButtonRing;
                _touchPanelBeforeController = TouchPanel;
                _ledBeforeController = LedDevice;
                AndroidUsbController = controller;
                FallbackButtonRing = ButtonRing;
                ButtonRing = controller.ButtonRing;
                TouchPanel = controller.TouchPanel;
                LedDevice = controller.LedDevice;
                Register(controller);
                Generation++;
                SetCabinetLedEnabled(true);
                MajDebug.LogInfo(nameof(GameDeviceManager), "Android USB controller enabled");
            }
            else if (transport is null && AndroidUsbController is not null)
            {
                var controller = AndroidUsbController;
                _devices.Remove(controller);
                AndroidUsbController = null;
                FallbackButtonRing = null;
                ButtonRing = _ringBeforeController;
                TouchPanel = _touchPanelBeforeController;
                LedDevice = _ledBeforeController;
                _ringBeforeController = null;
                _touchPanelBeforeController = null;
                _ledBeforeController = null;
                Generation++;
                SetCabinetLedEnabled(false);
                controller.Dispose();
                MajDebug.LogInfo(nameof(GameDeviceManager), "Android USB controller disabled");
            }
            return AndroidUsbController;
        }

        /// <summary>Follows the controller session with the Android cabinet lighting; other platforms keep their own rule.</summary>
        /// <param name="enabled">Whether a controller session is active.</param>
        static void SetCabinetLedEnabled(bool enabled)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            CabinetLed.SetAndroidUsbControllerEnabled(enabled);
#endif
        }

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
