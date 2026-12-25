#if UNITY_STANDALONE
using System;
using System.Threading;

#nullable enable
namespace MajdataPlay.IO
{
#if GODOT
    /// <summary>Publishes physical Godot key changes through the original button ring state buffer.</summary>
    internal sealed class KeyboardButtonRingDevice : IButtonRingDevice
#else
    internal sealed class KeyboardButtonRingDevice : IODevice, IButtonRingDevice
#endif
    {
        readonly InputStateBuffer _states = new InputStateBuffer(12);
        readonly bool[] _buttonRealTimeStates = new bool[12];
#if GODOT
        /// <inheritdoc/>
        public bool IsConnected => true;

        /// <summary>Samples each host event immediately so a short press retains its original timestamp.</summary>
        internal void Sample()
#else
        protected override string DaemonThreadName => "IO/ButtonRing Thread";
        protected override TimeSpan PollingInterval =>
            TimeSpan.FromMilliseconds(MajEnv.SystemSettings.IO.InputDevice.ButtonRing.PollingRateMs);
        protected override bool Connect(CancellationToken token) => true;
        protected override void Parse(ReadOnlySpan<byte> data) { }
        protected override void Update(CancellationToken token)
#endif
        {
            var bindings = KeyboardHelper.ButtonBindings;
            for (var i = 0; i < bindings.Length; i++)
            {
                _buttonRealTimeStates[i] = KeyboardHelper.IsKeyDown(bindings[i]);
            }
            _states.Publish(_buttonRealTimeStates);
        }
#if GODOT
        /// <summary>Clears transient edges when the host moves to another screen.</summary>
        internal void Reset()
        {
            _states.Clear();
            _states.OnPreUpdate();
        }

        /// <inheritdoc/>
        public void OnPreUpdate()
        {
            _states.OnPreUpdate();
        }
#else
        protected override void OnDisconnected() => _states.Clear();
        public override void OnPreUpdate() => _states.OnPreUpdate();
#endif
        public void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) => _states.CopyTo(states, hadOn, hadOff);
        public void ReadButtonEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks) => _states.CopyToEdgeTicks(pressTicks, releaseTicks);
        public bool IsButtonCurrentlyOn(int index) => _states.IsCurrentlyOn(index);
    }
}
#endif
