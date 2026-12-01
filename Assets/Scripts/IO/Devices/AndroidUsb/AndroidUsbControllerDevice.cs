#nullable enable
using System;
using System.Runtime.InteropServices;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.AndroidController;
using UnityEngine;

namespace MajdataPlay.IO
{
    /// <summary>
    /// Owns the active Android USB controller session and publishes its input, lighting and connection state once per
    /// game frame. Its three capability views, <see cref="ButtonRing"/>, <see cref="TouchPanel"/> and
    /// <see cref="LedDevice"/>, share that single poll, so every latched edge is consumed exactly once. Controllers whose
    /// protocol runs in Java (Oniimai) deliver one folded input frame; Maimoller delivers its raw HID reports, which are
    /// decoded with the shared <see cref="DaoProtocol"/> codec. Session start, status, input and lighting each retry on
    /// their own backoff, so a failing lighting channel never stops input. All members run on the Unity main thread.
    /// </summary>
    internal sealed class AndroidUsbControllerDevice : IGameDevice, IDisposable
    {
        /// <summary>The profile identifier of Maimoller controllers, whose HID reports are decoded in Unity.</summary>
        internal const string MaimollerProfileId = "maimoller";
        /// <summary>The Java status code of a connected controller.</summary>
        internal const int StatusConnected = 6;
        /// <summary>The Java status code of a connected controller waiting for every control to be released.</summary>
        internal const int StatusReleaseInputs = 9;
        /// <summary>The Java status code of a connected controller whose lighting channel failed.</summary>
        internal const int StatusLedError = 11;
        /// <summary>The batch flag that reports dropped HID input reports.</summary>
        internal const int HidReportsDroppedFlag = 1;

        /// <summary>The interval between controller status reads, in seconds.</summary>
        private const float StatusInterval = .25f;
        /// <summary>The first retry delay of a failed call group, in seconds.</summary>
        private const float FirstRetryDelay = 1f;
        /// <summary>The longest retry delay of a failed call group, in seconds.</summary>
        private const float MaxRetryDelay = 30f;

        /// <summary>The Java session.</summary>
        private readonly IAndroidUsbControllerTransport _transport;
        /// <summary>Returns the current unscaled time in seconds.</summary>
        private readonly Func<float> _clock;
        /// <summary>Returns whether a Unity text field has focus.</summary>
        private readonly Func<bool> _textFocus;
        /// <summary>The input of the current game frame.</summary>
        private readonly AndroidControllerInputState _input = new();
        /// <summary>The backoff of starting the Java session.</summary>
        private readonly AndroidControllerRetry _sessionRetry = new(FirstRetryDelay, MaxRetryDelay);
        /// <summary>The backoff of the status reads.</summary>
        private readonly AndroidControllerRetry _statusRetry = new(FirstRetryDelay, MaxRetryDelay);
        /// <summary>The backoff of the input reads.</summary>
        private readonly AndroidControllerRetry _inputRetry = new(FirstRetryDelay, MaxRetryDelay);
        /// <summary>The backoff of the lighting writes.</summary>
        private readonly AndroidControllerRetry _lightingRetry = new(FirstRetryDelay, MaxRetryDelay);
        /// <summary>The touch states of one decoded HID report.</summary>
        private readonly bool[] _reportTouch = new bool[DaoProtocol.SensorCount];
        /// <summary>The button states of one decoded HID report.</summary>
        private readonly bool[] _reportButtons = new bool[DaoProtocol.ButtonCount];
        /// <summary>The latest ring colors written by the game.</summary>
        private readonly Color[] _ledColors = new Color[DaoProtocol.RingLedCount];
        /// <summary>The reusable Java lighting frame: eight packed ring colors and the cabinet light.</summary>
        private readonly int[] _lightFrame = new int[DaoProtocol.RingLedCount + 1];
        /// <summary>The reusable Maimoller output report; Java sizes it to the descriptor and sets its report ID.</summary>
        private readonly sbyte[] _hidOutput = new sbyte[DaoProtocol.MinOutputReportLength];
        /// <summary>The latest cabinet brightness written by the game.</summary>
        private byte _cabinetBrightness = byte.MaxValue;
        /// <summary>Whether the latest lighting frame has not been delivered yet.</summary>
        private bool _lightsPending;
        /// <summary>Whether a lighting frame was delivered, so shutdown blanks the lights.</summary>
        private bool _lightsDelivered;
        /// <summary>The identifier of the bound profile, or an empty string.</summary>
        private string _profile = string.Empty;
        /// <summary>The profile whose input <see cref="_input"/> holds.</summary>
        private string _inputProfile = string.Empty;
        /// <summary>The latest Java status code.</summary>
        private int _status;
        /// <summary>The time of the next status read.</summary>
        private float _nextStatus;
        /// <summary>The text-field focus last reported to Java.</summary>
        private bool _textFocused;
        /// <summary>Whether <see cref="_textFocused"/> was reported at least once.</summary>
        private bool _textFocusReported;
        /// <summary>Whether the Java session runs.</summary>
        private bool _sessionStarted;
        /// <summary>Whether <see cref="Dispose"/> ran.</summary>
        private bool _disposed;

        /// <summary>Creates the device; the Java session starts at the first <see cref="OnPreUpdate"/>.</summary>
        /// <param name="transport">The Java session.</param>
        /// <param name="clock">Returns the current unscaled time in seconds; null selects <see cref="Time.unscaledTime"/>.</param>
        /// <param name="textFocus">Returns whether a Unity text field has focus; null selects <see cref="InputManager.SuppressKeyboardGameButtons"/>.</param>
        /// <exception cref="ArgumentNullException"><paramref name="transport"/> is null.</exception>
        public AndroidUsbControllerDevice(IAndroidUsbControllerTransport transport, Func<float>? clock = null,
                                          Func<bool>? textFocus = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _clock = clock ?? (() => Time.unscaledTime);
            _textFocus = textFocus ?? (() => InputManager.SuppressKeyboardGameButtons);
            ButtonRing = new AndroidUsbButtonRingDevice(this);
            TouchPanel = new AndroidUsbTouchPanelDevice(this);
            LedDevice = new AndroidUsbLedDevice(this);
        }

        /// <summary>Gets the button ring view of the controller.</summary>
        public AndroidUsbButtonRingDevice ButtonRing { get; }
        /// <summary>Gets the touch panel view of the controller.</summary>
        public AndroidUsbTouchPanelDevice TouchPanel { get; }
        /// <summary>Gets the lighting view of the controller.</summary>
        public AndroidUsbLedDevice LedDevice { get; }
        /// <summary>Gets whether the controller reports a live touch stream.</summary>
        public bool IsTouchConnected { get; private set; }
        /// <summary>Gets whether the controller reports a live button stream.</summary>
        public bool IsButtonConnected { get; private set; }
        /// <summary>Gets whether the lighting channel of the controller is open and has not failed.</summary>
        public bool IsLedConnected { get; private set; }
        /// <summary>Gets whether any input or lighting channel of the controller is connected.</summary>
        public bool IsConnected => IsTouchConnected || IsButtonConnected || IsLedConnected;
        /// <summary>Gets the input of the current game frame.</summary>
        internal AndroidControllerInputState Input => _input;

        /// <summary>
        /// Starts the Java session when needed, then reads the status, the input and the pending lighting frame once.
        /// Does nothing after <see cref="Dispose"/>.
        /// </summary>
        public void OnPreUpdate()
        {
            if (_disposed)
            {
                return;
            }
            var now = _clock();
            if (!StartSession(now))
            {
                ReleaseInput();
                return;
            }
            RefreshStatus(now);
            PollInput(now);
            FlushLights(now);
        }

        /// <summary>Buffers the ring colors and the cabinet brightness for the next frame's lighting write.</summary>
        /// <param name="colors">The ring colors, at least eight entries.</param>
        /// <param name="cabinetBrightness">The cabinet light brightness.</param>
        /// <exception cref="ArgumentException"><paramref name="colors"/> has fewer than eight entries.</exception>
        public void WriteLeds(ReadOnlySpan<Color> colors, byte cabinetBrightness)
        {
            if (colors.Length < _ledColors.Length)
            {
                throw new ArgumentException("Eight ring colors are required.", nameof(colors));
            }
            if (_cabinetBrightness != cabinetBrightness)
            {
                _cabinetBrightness = cabinetBrightness;
                _lightsPending = true;
            }
            for (var i = 0; i < _ledColors.Length; i++)
            {
                if (_ledColors[i] != colors[i])
                {
                    _ledColors[i] = colors[i];
                    _lightsPending = true;
                }
            }
        }

        /// <summary>
        /// Blanks the lights once when a lighting frame was delivered, releases every control and stops the Java session.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            ReleaseInput();
            IsLedConnected = false;
            if (!_sessionStarted)
            {
                return;
            }
            try
            {
                if (_lightsDelivered)
                {
                    Array.Clear(_ledColors, 0, _ledColors.Length);
                    _cabinetBrightness = 0;
                    SendLights();
                }
            }
            catch (Exception e)
            {
                MajDebug.LogWarning(nameof(AndroidUsbControllerDevice), "Blanking the lights failed: " + e.Message);
            }
            try
            {
                _transport.SetEnabled(false);
                MajDebug.LogInfo(nameof(AndroidUsbControllerDevice), "Android USB controller session stopped");
            }
            catch (Exception e)
            {
                MajDebug.LogError(nameof(AndroidUsbControllerDevice), "Stopping the controller session failed: " + e.Message);
            }
            _sessionStarted = false;
        }

        /// <summary>Starts the Java session on its own backoff.</summary>
        /// <param name="now">The current time in seconds.</param>
        /// <returns>True while the session runs.</returns>
        private bool StartSession(float now)
        {
            if (_sessionStarted)
            {
                return true;
            }
            if (!_sessionRetry.IsReady(now))
            {
                return false;
            }
            try
            {
                _transport.SetEnabled(true);
                _sessionStarted = true;
                _sessionRetry.Succeed();
                MajDebug.LogInfo(nameof(AndroidUsbControllerDevice), "Android USB controller session started");
                return true;
            }
            catch (Exception e)
            {
                Fail(_sessionRetry, "Session", now, e);
                return false;
            }
        }

        /// <summary>Reads the status, the bound profile and the lighting connection at a limited rate.</summary>
        /// <param name="now">The current time in seconds.</param>
        private void RefreshStatus(float now)
        {
            if (now < _nextStatus || !_statusRetry.IsReady(now))
            {
                return;
            }
            _nextStatus = now + StatusInterval;
            try
            {
                _status = _transport.ControllerStatus();
                var profile = _transport.ControllerProfile();
                if (profile != _profile)
                {
                    // A newly bound controller receives the current lights even when the game did not change them.
                    _profile = profile;
                    _lightsPending = true;
                }
                IsLedConnected = _transport.LightsConnected();
                Succeed(_statusRetry, "Status");
            }
            catch (Exception e)
            {
                IsLedConnected = false;
                Fail(_statusRetry, "Status", now, e);
            }
        }

        /// <summary>Reads and consumes one frame of input in the format of the bound profile.</summary>
        /// <param name="now">The current time in seconds.</param>
        private void PollInput(float now)
        {
            if (!_inputRetry.IsReady(now))
            {
                ReleaseInput();
                return;
            }
            try
            {
                ReportTextFocus();
                if (_inputProfile != _profile)
                {
                    // A new binding starts released, so no control of the previous controller stays held.
                    _input.Release();
                    _inputProfile = _profile;
                }
                if (_profile == MaimollerProfileId)
                {
                    DecodeHidReports(_transport.PollHidReports());
                    var connected = _status == StatusConnected || _status == StatusReleaseInputs || _status == StatusLedError;
                    IsTouchConnected = connected;
                    IsButtonConnected = connected;
                }
                else
                {
                    var frame = _transport.PollInput();
                    if (!_input.ApplyFrame(frame))
                    {
                        _input.Release();
                    }
                    var status = frame is null || frame.Length != AndroidControllerFrame.FrameLength
                        ? 0 : frame[AndroidControllerFrame.StatusIndex];
                    IsTouchConnected = (status & AndroidControllerFrame.TouchConnectedFlag) != 0;
                    IsButtonConnected = (status & AndroidControllerFrame.ButtonConnectedFlag) != 0;
                }
                Succeed(_inputRetry, "Input");
            }
            catch (Exception e)
            {
                ReleaseInput();
                Fail(_inputRetry, "Input", now, e);
            }
        }

        /// <summary>
        /// Decodes every HID input report of a batch in arrival order, so a tap between two frames is kept. When Java
        /// dropped reports, its newest report is still in the batch and gives the current held state.
        /// </summary>
        /// <param name="batch">The batch described by <see cref="IAndroidUsbControllerTransport.PollHidReports"/>, or null.</param>
        private void DecodeHidReports(sbyte[]? batch)
        {
            _input.BeginObservations();
            if (batch is not null && batch.Length > 0)
            {
                var bytes = MemoryMarshal.Cast<sbyte, byte>(batch.AsSpan());
                if ((bytes[0] & HidReportsDroppedFlag) != 0)
                {
                    MajDebug.LogDebug(nameof(AndroidUsbControllerDevice), "HID input reports were dropped; resynchronizing");
                }
                var offset = 1;
                while (offset < bytes.Length)
                {
                    var length = bytes[offset];
                    offset++;
                    if (offset + length > bytes.Length)
                    {
                        break;
                    }
                    var report = bytes.Slice(offset, length);
                    offset += length;
                    if (DaoProtocol.TryDecodeInput(report, _reportTouch, _reportButtons))
                    {
                        _input.Observe(_reportTouch, _reportButtons);
                    }
                }
            }
            _input.EndObservations();
        }

        /// <summary>Delivers the latest lighting frame on its own backoff when it changed.</summary>
        /// <param name="now">The current time in seconds.</param>
        private void FlushLights(float now)
        {
            if (!_lightsPending || _profile.Length == 0 || !_lightingRetry.IsReady(now))
            {
                return;
            }
            try
            {
                SendLights();
                _lightsPending = false;
                Succeed(_lightingRetry, "Lighting");
            }
            catch (Exception e)
            {
                IsLedConnected = false;
                Fail(_lightingRetry, "Lighting", now, e);
            }
        }

        /// <summary>Sends the buffered lighting frame in the format of the bound profile.</summary>
        private void SendLights()
        {
            if (_profile == MaimollerProfileId)
            {
                DaoProtocol.EncodeOutput(MemoryMarshal.Cast<sbyte, byte>(_hidOutput.AsSpan()), 0, _ledColors,
                    _cabinetBrightness, 1f);
                _lightsDelivered |= _transport.SubmitHidOutput(_hidOutput);
                return;
            }
            for (var i = 0; i < _ledColors.Length; i++)
            {
                Color32 color = _ledColors[i];
                _lightFrame[i] = (color.r << 16) | (color.g << 8) | color.b;
            }
            _lightFrame[_ledColors.Length] = _cabinetBrightness * 0x010101;
            _transport.SubmitLights(_lightFrame);
            _lightsDelivered = true;
        }

        /// <summary>Tells Java when a Unity text field gains or loses focus; only changes cross JNI.</summary>
        private void ReportTextFocus()
        {
            var focused = _textFocus();
            if (_textFocusReported && focused == _textFocused)
            {
                return;
            }
            _transport.SetTextInputFocused(focused);
            _textFocused = focused;
            _textFocusReported = true;
        }

        /// <summary>Releases every control and reports the input streams as disconnected.</summary>
        private void ReleaseInput()
        {
            _input.Release();
            IsTouchConnected = false;
            IsButtonConnected = false;
        }

        /// <summary>Clears a backoff and logs a recovery.</summary>
        /// <param name="retry">The backoff of the call group.</param>
        /// <param name="name">The call group name.</param>
        private static void Succeed(AndroidControllerRetry retry, string name)
        {
            if (retry.Succeed())
            {
                MajDebug.LogInfo(nameof(AndroidUsbControllerDevice), name + " recovered");
            }
        }

        /// <summary>Records a failed call group and logs its next retry.</summary>
        /// <param name="retry">The backoff of the call group.</param>
        /// <param name="name">The call group name.</param>
        /// <param name="now">The current time in seconds.</param>
        /// <param name="error">The failure.</param>
        private static void Fail(AndroidControllerRetry retry, string name, float now, Exception error)
        {
            var delay = retry.Fail(now);
            MajDebug.LogWarning(nameof(AndroidUsbControllerDevice), $"{name} failed, retry in {delay:0.#}s: {error.Message}");
        }
    }
}
