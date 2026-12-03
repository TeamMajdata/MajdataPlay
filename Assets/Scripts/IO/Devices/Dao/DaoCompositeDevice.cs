#if UNITY_STANDALONE
using System;
using System.Threading;
using UnityEngine;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>A single Maimoller connection supplies buttons, touch and optionally LEDs.</summary>
    internal sealed class DaoCompositeDevice : HidDevice, IButtonRingDevice, ITouchPanelDevice, ILedDevice
    {
        readonly InputStateBuffer _buttons = new InputStateBuffer(12);
        readonly InputStateBuffer _touch = new InputStateBuffer(35);
        readonly bool[] _reportTouch = new bool[35];
        readonly DaoLedOutput _leds = new DaoLedOutput();
        readonly object _reportLock = new object();
        readonly bool _readInputs;
        readonly bool _writeLeds;

        public DaoCompositeDevice(bool writeLeds) : this(
            MajEnv.SystemSettings.IO.InputDevice.ButtonRing.Enable || MajEnv.SystemSettings.IO.InputDevice.TouchPanel.Enable,
            writeLeds)
        {
        }

        DaoCompositeDevice(bool readInputs, bool writeLeds)
            // Input and output share one physical HID connection. Preserve the LED connection
            // settings when this device is used exclusively for lighting.
            : base(readInputs ? IODetector.ButtonRingHidConnInfo : IODetector.LedDeviceHidConnInfo)
        {
            _readInputs = readInputs;
            _writeLeds = writeLeds;
        }

        protected override string DaemonThreadName => "IO/Dao Thread";
        protected override TimeSpan PollingInterval
        {
            get
            {
                var input = MajEnv.SystemSettings.IO.InputDevice;
                var interval = double.MaxValue;
                if (input.ButtonRing.Enable) interval = Math.Min(interval, input.ButtonRing.PollingRateMs);
                if (input.TouchPanel.Enable) interval = Math.Min(interval, input.TouchPanel.PollingRateMs);
                if (_writeLeds) interval = Math.Min(interval, MajEnv.SystemSettings.IO.OutputDevice.Led.RefreshRateMs);
                return TimeSpan.FromMilliseconds(interval == double.MaxValue ? 0 : Math.Max(0, interval));
            }
        }

        protected override void OnConnected(CancellationToken token)
        {
            base.OnConnected(token);
            // Poll output even when the input report stream is idle.
            if (_readInputs && _writeLeds)
                Stream!.ReadTimeout = (int)Math.Max(1, Math.Min(10, MajEnv.SystemSettings.IO.OutputDevice.Led.RefreshRateMs));
            _leds.Reset();
        }

        protected override void Update(CancellationToken token)
        {
            if (_writeLeds) _leds.WriteTo(Stream!, Device!);
            if (_readInputs) base.Update(token);
        }

        protected override void Parse(ReadOnlySpan<byte> report)
        {
            lock (_reportLock)
            {
                Span<bool> states = stackalloc bool[DaoProtocol.ButtonCount];
                if (!DaoProtocol.TryDecodeInput(report, _reportTouch, states))
                {
                    return;
                }
                KeyboardHelper.ReadFunctionButtons(states);
                _buttons.Publish(states);
                _touch.Publish(_reportTouch);
            }
        }

        protected override void OnDisconnected()
        {
            lock (_reportLock)
            {
                _buttons.Clear();
                _touch.Clear();
            }
        }

        public override void OnPreUpdate()
        {
            lock (_reportLock)
            {
                _buttons.OnPreUpdate();
                _touch.OnPreUpdate();
            }
        }

        public void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) => _buttons.CopyTo(states, hadOn, hadOff);
        public void ReadButtonEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks) => _buttons.CopyToEdgeTicks(pressTicks, releaseTicks);
        public bool IsButtonCurrentlyOn(int index) => _buttons.IsCurrentlyOn(index);
        public void ReadTouchPanel(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) => _touch.CopyTo(states, hadOn, hadOff);
        public void ReadTouchPanelEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks) => _touch.CopyToEdgeTicks(pressTicks, releaseTicks);
        public bool IsSensorCurrentlyOn(int index) => _touch.IsCurrentlyOn(index);
        public void WriteLeds(ReadOnlySpan<Color> colors, byte cabinetBrightness) => _leds.WriteLeds(colors, cabinetBrightness);
    }
}
#endif
