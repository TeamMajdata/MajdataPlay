#if UNITY_STANDALONE
#nullable enable
using System;
using System.IO;
using System.Text;
using System.Threading;
using HidSharp;
using MajdataPlay.Diagnostics;

namespace MajdataPlay.IO
{
    /// <summary>The general and Yuan serial touch-panel protocol.</summary>
    internal sealed class RosenTouchPanelDevice : SerialDevice, ITouchPanelDevice
    {
        readonly InputStateBuffer _states = new(RosenProtocol.TouchSlotCount);
        /// <summary>Frames the stream without body validation, as this device always has.</summary>
        readonly RosenTouchStreamParser _parser = new(validateBody: false);

        public RosenTouchPanelDevice() : base(IODetector.TouchPanelSerialConnInfo) { }

        protected override string DaemonThreadName => "IO/TouchPanel Thread";
        protected override TimeSpan PollingInterval =>
            TimeSpan.FromMilliseconds(MajEnv.SystemSettings.IO.InputDevice.TouchPanel.PollingRateMs);

        public override void OnPreUpdate() => _states.OnPreUpdate();
        public void ReadTouchPanel(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) =>
            _states.CopyTo(states, hadOn, hadOff);
        public void ReadTouchPanelEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks) =>
            _states.CopyToEdgeTicks(pressTicks, releaseTicks);
        public bool IsSensorCurrentlyOn(int index) => _states.IsCurrentlyOn(index);

        protected override void OnConnected(CancellationToken token)
        {
            _parser.Reset();
            var stream = Stream!;
            var readTimeout = stream.ReadTimeout;
            stream.ReadTimeout = 2000;
            try
            {
                if (!InitTouchPanel(stream, token))
                    throw new IOException("Failed to initialize the touch panel");
            }
            finally
            {
                if (!token.IsCancellationRequested)
                    stream.ReadTimeout = readTimeout;
            }
        }

        protected override void OnDisconnected()
        {
            _parser.Reset();
            _states.Clear();
        }

        /// <summary>Publishes every touch frame completed by the received bytes.</summary>
        /// <param name="data">The received bytes.</param>
        protected override void Parse(ReadOnlySpan<byte> data)
        {
            Span<bool> states = stackalloc bool[RosenProtocol.TouchSlotCount];
            while (_parser.TryRead(ref data, out var slots))
            {
                RosenProtocol.UnpackTouchSlots(slots, states);
                // Publish every complete report, including pulses within a single read.
                _states.Publish(states);
            }
        }

        static bool InitTouchPanel(SerialStream serialStream, CancellationToken token)
        {
            try
            {
                MajDebug.LogInfo(nameof(RosenTouchPanelDevice), $"Starting to initialize the touch panel...");
                var sensConfig = MajEnv.SystemSettings.IO.InputDevice.TouchPanel.Sensitivities;
                var index = RosenProtocol.TouchPanelSide(IODetector.PlayerIndex);
                var sens = (sensConfig.A, sensConfig.B, sensConfig.C, sensConfig.D, sensConfig.E);
                MajDebug.LogInfo(nameof(RosenTouchPanelDevice), $"Sensitivities:\nA:{sens.A}\nB:{sens.B}\nC:{sens.C}\nD:{sens.D}\nE:{sens.E}");
                //see also https://github.com/Sucareto/Mai2Touch/tree/main/Mai2Touch
                serialStream.Write(RosenProtocol.TouchResetCommand);
                MajDebug.LogDebug(nameof(RosenTouchPanelDevice), $"Sent: {RosenProtocol.TouchResetCommand}");
                MajDebug.LogInfo(nameof(RosenTouchPanelDevice), "Waiting for TouchPanel reset");
#if UNITY_STANDALONE_LINUX
                if (token.WaitHandle.WaitOne(4000)) token.ThrowIfCancellationRequested();
#elif UNITY_STANDALONE_WIN
                // Calling Thread.Sleep on Windows causes the driver to hang
                // So we read the first 10 bytes returned by the device to determine whether the reset is complete
                try
                {
                    Span<byte> buffer = stackalloc byte[10];
                    var offset = 0;
                    while (offset < 10)
                    {
                        token.ThrowIfCancellationRequested();
                        var read = serialStream.Read(buffer.Slice(offset, 10 - offset));
                        if (read == 0) throw new IOException("Touch panel disconnected during reset");
                        offset += read;
                    }
                    MajDebug.LogDebug(nameof(RosenTouchPanelDevice), $"Recv: {Encoding.UTF8.GetString(buffer)}");
                }
                catch (TimeoutException)
                {
                    MajDebug.LogWarning(nameof(RosenTouchPanelDevice), "RSET read response timeout");
                }
#endif
                MajDebug.LogInfo(nameof(RosenTouchPanelDevice), "TouchPanel has been reset");

                serialStream.Write(RosenProtocol.TouchHaltCommand);
                MajDebug.LogDebug(nameof(RosenTouchPanelDevice), $"Sent: {RosenProtocol.TouchHaltCommand}");
                //send ratio
                for (var a = RosenProtocol.TouchFirstSensorCode; a <= RosenProtocol.TouchLastSensorCode; a++)
                {
                    var cmd = RosenProtocol.FormatTouchRatioCommand(index, a);
                    serialStream.Write(cmd);
                    MajDebug.LogDebug(nameof(RosenTouchPanelDevice), $"Sent: {cmd}");
                }
                try
                {
                    for (var a = RosenProtocol.TouchFirstSensorCode; a <= RosenProtocol.TouchLastSensorCode; a++)
                    {
                        var value = RosenProtocol.GetTouchSensitivityValue(a, sens);
                        var cmd = RosenProtocol.FormatTouchSensitivityCommand(index, a, value);
                        serialStream.Write(cmd);
                        MajDebug.LogDebug(nameof(RosenTouchPanelDevice), $"Sent: {cmd}");
                    }
                }
                catch (TimeoutException)
                {
                    MajDebug.LogWarning(nameof(RosenTouchPanelDevice), $"TouchPanel does not support sensitivity override: Write timeout");
                }
                catch (Exception e)
                {
                    MajDebug.LogError(nameof(RosenTouchPanelDevice), $"Failed to override sensitivity: \n{e}");
                    return false;
                }
                serialStream.Write(RosenProtocol.TouchStatCommand);
                MajDebug.LogDebug(nameof(RosenTouchPanelDevice), $"Sent: {RosenProtocol.TouchStatCommand}");
                MajDebug.LogInfo(nameof(RosenTouchPanelDevice), "Initialization complete.");
                return true;
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                return false;
            }
        }
    }
}
#endif
