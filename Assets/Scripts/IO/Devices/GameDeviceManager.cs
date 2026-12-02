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
        /// <summary>
        /// Raised on the main thread after a published capability was replaced at runtime, such as when the Android USB
        /// controller session is switched on or off, so that initialized consumers read the published devices again.
        /// </summary>
        internal static event Action? DevicesRepublished;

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
        /// <see cref="IOOptions.AndroidUsbControllerEnabled"/>, and applies the controller type and input mode to a
        /// running session at once. Only the Android player has a session; elsewhere this does nothing.
        /// </summary>
        internal static void ApplyAndroidUsbControllerSetting()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!_initialized)
            {
                return;
            }
            var io = MajEnv.SystemSettings.IO;
            if (io.AndroidUsbControllerEnabled)
            {
                SetAndroidUsbController(new AndroidUsbBridgeTransport());
                AndroidUsbController?.Configure(ToPreferredProfileId(io.AndroidUsbControllerProfile),
                    ToInputMode(io.AndroidUsbInputMode));
            }
            else
            {
                SetAndroidUsbController(null);
                ReconcileUsbAttachAliasOnce();
            }
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Whether the USB attach alias was reconciled with the OFF setting in this process.</summary>
        static bool _attachAliasReconciled;

        /// <summary>
        /// Disables the USB attach alias once per process while the feature is off, in case an earlier run left it
        /// enabled (for example after the settings file was reset). Java only checks and updates the alias component
        /// state; no session, receiver or worker starts.
        /// </summary>
        static void ReconcileUsbAttachAliasOnce()
        {
            if (_attachAliasReconciled)
            {
                return;
            }
            _attachAliasReconciled = true;
            try
            {
                AndroidUsbBridgeTransport.DisableAttachAliasIfEnabled();
            }
            catch (Exception e)
            {
                MajDebug.LogWarning(nameof(GameDeviceManager), "Reconciling the USB attach alias failed: " + e.Message);
            }
        }
#endif

        /// <summary>
        /// Installs or removes the Android USB controller session. Installing registers the session once for ticking,
        /// publishes its ring, touch panel and LED views, and keeps the previously published ring as the fallback while
        /// the controller ring is unavailable. Removing stops the session and restores the previous capabilities. Both
        /// raise <see cref="DevicesRepublished"/>; a request matching the current state changes nothing.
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
                SetCabinetLedEnabled(true);
                DevicesRepublished?.Invoke();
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
                SetCabinetLedEnabled(false);
                DevicesRepublished?.Invoke();
                controller.Dispose();
                MajDebug.LogInfo(nameof(GameDeviceManager), "Android USB controller disabled");
            }
            return AndroidUsbController;
        }

        /// <summary>Returns the profile identifier a controller type setting selects.</summary>
        /// <param name="option">The controller type setting.</param>
        /// <returns>
        /// Null for automatic recognition, otherwise the identifier of the General or Dao profile; an undefined value
        /// selects automatic recognition.
        /// </returns>
        internal static string? ToPreferredProfileId(AndroidUsbControllerProfileOption option)
        {
            return option switch
            {
                AndroidUsbControllerProfileOption.General => GeneralAndroidUsbProfile.ProfileId,
                AndroidUsbControllerProfileOption.Dao => DaoAndroidUsbProfile.ProfileId,
                _ => null,
            };
        }

        /// <summary>Returns the controller input mode an input mode setting selects.</summary>
        /// <param name="option">The input mode setting.</param>
        /// <returns>The input mode; an undefined value selects the IO4 report.</returns>
        internal static AndroidUsbInputMode ToInputMode(AndroidUsbInputModeOption option)
        {
            return option switch
            {
                AndroidUsbInputModeOption.Key1 => AndroidUsbInputMode.Key1,
                AndroidUsbInputModeOption.Key2 => AndroidUsbInputMode.Key2,
                _ => AndroidUsbInputMode.Io4,
            };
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
