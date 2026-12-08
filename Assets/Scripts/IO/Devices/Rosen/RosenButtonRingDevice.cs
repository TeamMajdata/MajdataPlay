#if UNITY_STANDALONE
#nullable enable
using System;
namespace MajdataPlay.IO
{
    /// <summary>The SEGA IO4 HID button ring; <see cref="RosenProtocol.TryDecodeIo4Slots"/> decodes its reports.</summary>
    internal sealed class RosenButtonRingDevice : HidDevice, IButtonRingDevice
    {
        readonly InputStateBuffer _buttons = new InputStateBuffer(RosenProtocol.ButtonSlotCount);

        public RosenButtonRingDevice() : base(IODetector.ButtonRingHidConnInfo) { }
        protected override string DaemonThreadName => "IO/ButtonRing Thread";
        protected override TimeSpan PollingInterval =>
            TimeSpan.FromMilliseconds(MajEnv.SystemSettings.IO.InputDevice.ButtonRing.PollingRateMs);

        protected override void OnDisconnected() => _buttons.Clear();
        public override void OnPreUpdate() => _buttons.OnPreUpdate();
        public void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) =>
            _buttons.CopyTo(states, hadOn, hadOff);
        public void ReadButtonEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks) =>
            _buttons.CopyToEdgeTicks(pressTicks, releaseTicks);
        public bool IsButtonCurrentlyOn(int index) => _buttons.IsCurrentlyOn(index);

        /// <summary>Publishes the buttons of one IO4 input report, merged with the keyboard function buttons.</summary>
        /// <param name="reportData">The input report, including the report ID; a too short report is ignored.</param>
        protected override void Parse(ReadOnlySpan<byte> reportData)
        {
            Span<bool> buffer = stackalloc bool[RosenProtocol.ButtonSlotCount];
            if (!RosenProtocol.TryDecodeIo4Slots(reportData, IODetector.PlayerIndex, buffer))
            {
                return;
            }
            KeyboardHelper.ReadFunctionButtons(buffer);
            _buttons.Publish(buffer);
        }
    }
}
#endif
