#nullable enable
using MajdataPlay.IO.Storage;
using MajdataPlay.Diagnostics;
using MajdataPlay.Utils;
using System;
using System.Threading;
using System.Threading.Tasks;
using WebSocketSharp;

namespace MajdataPlay.Recording
{
    public class OBSRecorder : IRecorder
    {
        private WebSocket _webSocket = new("ws://127.0.0.1:4455");
        private bool _disposed = false;
        string _name = "";
        string _obsOutPath = "";
        /// <summary>Connection state published by the websocket callback thread.</summary>
        private volatile bool _connected;

        /// <summary>Last acknowledged recording state.</summary>
        private volatile bool _recording;

        /// <summary>Prevents a second stop while navigation and shutdown share the same recording.</summary>
        private int _stopPending;

        /// <summary>Whether OBS has not answered the latest start request.</summary>
        private volatile bool _startPending;

        /// <summary>Whether a stop overtook its start and must be repeated once OBS is recording.</summary>
        private volatile bool _stopAfterStart;

        /// <summary>Whether OBS reported that the output of the latest start is running.</summary>
        private volatile bool _outputStarted;

        /// <summary>Whether this recorder closes the transport itself.</summary>
        private volatile bool _closing;

        /// <summary>Gets whether OBS records or is about to record for this player.</summary>
        private bool HasTake => _recording || _startPending;

        /// <inheritdoc/>
        public bool IsConnected
        {
            get => _connected;
            set => _connected = value;
        }

        /// <inheritdoc/>
        public bool IsRecording
        {
            get => _recording;
            set => _recording = value;
        }

        private const string StartRecordMessage = @"{
                    ""op"": 6,
                    ""d"": {
                        ""requestType"": ""StartRecord"",
                        ""requestId"": ""start_recording""
                    }
                }";

        private const string StopRecordMessage = @"{
                    ""op"": 6,
                    ""d"": {
                        ""requestType"": ""StopRecord"",
                        ""requestId"": ""stop_recording""
                    }
                }";

        private const string AuthenticateMessage = @"{
                    ""op"": 1,
                    ""d"": {
                        ""rpcVersion"": 1
                    }
                }";

        public OBSRecorder() => Init();

        public void Init()
        {
            _webSocket.OnMessage += OnMessageReceived;
            _webSocket.OnClose += OnClosed;
            try
            {
                Connect();
                Authenticate();
            }
            catch
            {
                IsConnected = false;
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;
            if (disposing)
            {
                Disconnect();
                _webSocket.OnMessage -= OnMessageReceived;
                _webSocket.OnClose -= OnClosed;
            }

            _disposed = true;
        }

        ~OBSRecorder() => Dispose(false);

        /// <summary>Opens the transport to OBS.</summary>
        private void Connect()
        {
#if GODOT
            MajdataPlay.GodotPlayer.WebSocketConnector.Connect(_webSocket);
#else
            _webSocket.Connect();
#endif
        }

        private void Disconnect()
        {
            _closing = true;
            _webSocket.Close();
            ResetConnection();
        }

        /// <summary>Retires the acknowledged state when OBS closes the transport between scenes.</summary>
        /// <param name="sender">The websocket that was closed.</param>
        /// <param name="e">Close details supplied by the transport.</param>
        private void OnClosed(object? sender, CloseEventArgs e)
        {
            if (HasTake && !_closing)
            {
                MajDebug.LogWarning("OBS", "The connection closed during a recording. OBS may continue to record.");
            }
            ResetConnection();
        }

        /// <summary>Invalidates a disconnected recording before any further quit callbacks.</summary>
        private void ResetConnection()
        {
            IsConnected = false;
            IsRecording = false;
            _startPending = false;
            _stopAfterStart = false;
            Interlocked.Exchange(ref _stopPending, 0);
        }

        /// <summary>Requests a new recording, which stays pending until OBS answers.</summary>
        /// <exception cref="InvalidOperationException">The transport is not open.</exception>
        public void StartRecord()
        {
            _stopAfterStart = false;
            _outputStarted = false;
            _startPending = true;
            try
            {
                _webSocket.Send(StartRecordMessage);
            }
            catch
            {
                _startPending = false;
                throw;
            }
        }
        public async Task StartRecordAsync()
        {
            try
            {
                while (!IsConnected)
                {
                    Authenticate();
                    await Task.Delay(1000);
                }
            }
            catch
            {
                throw new OBSRecorderException();
            }

            await Task.Run(StartRecord);
        }
        /// <summary>Requests one stop for an acknowledged or pending recording, even when quitting during a save.</summary>
        public void StopRecord()
        {
            var starting = _startPending;
            if (!IsConnected || (!IsRecording && !starting))
            {
                return;
            }
            if (Interlocked.Exchange(ref _stopPending, 1) != 0)
            {
                return;
            }
            _stopAfterStart = starting;
            SendStop();
        }

        /// <summary>Repeats a stop that OBS rejected because its output was still starting.</summary>
        private void RetryStop()
        {
            if (!_stopAfterStart || !_outputStarted)
            {
                return;
            }
            if (Interlocked.Exchange(ref _stopPending, 1) != 0)
            {
                // The answer to the first request decides whether another one is needed.
                return;
            }
            SendStop();
            _stopAfterStart = false;
        }

        /// <summary>Waits while a stop depends on OBS reporting that the recording started.</summary>
        /// <param name="timeout">Longest delay added to quitting.</param>
        /// <remarks>Returns immediately unless the application quits before OBS acknowledged the start.</remarks>
        internal void WaitForPendingStart(TimeSpan timeout)
        {
            if (!SpinWait.SpinUntil(() => !_stopAfterStart, timeout))
            {
                MajDebug.LogWarning("OBS", "OBS did not confirm that the pending recording was stopped.");
            }
        }

        /// <summary>Sends the stop request reserved by the caller.</summary>
        private void SendStop()
        {
            try
            {
                _webSocket.Send(StopRecordMessage);
            }
            catch (InvalidOperationException) when (_webSocket.ReadyState != WebSocketState.Open)
            {
                ResetConnection();
            }
        }
        public async Task StopRecordAsync()
        {
            if (!IsConnected || !HasTake)
            {
                return;
            }
            await Task.Run(StopRecord);
        }
        private void Authenticate() => _webSocket.Send(AuthenticateMessage);
        public void OnLateUpdate()
        {

        }

        public void SetOutputName(string name)
        {
            _name = name;
        }
        private void OnMessageReceived(object sender, MessageEventArgs e)
        {
            try
            {
                var message = Serializer.Json.Deserialize<ReceivedMessage>(e.Data);
#if GODOT
                MajDebug.LogDebug("OBS", $"Received operation {message?.op}");
#else
                MajDebug.LogInfo("[OBS] Received: " + e.Data);
#endif
                switch (message.op)
                {
                    case 2: // Identified
                        {
                            IsConnected = true;
                            break;
                        }
                    case 7: // RequestResponse
                        {
                            if (message.d.requestType == "StartRecord")
                            {
                                if (message.d.requestStatus.result)
                                {
                                    IsRecording = true;
                                }
                                else
                                {
                                    _stopAfterStart = false;
                                    MajDebug.LogInfo("[OBS] Start Record Failed.");
                                }
                                _startPending = false;
                            }

                            if (message.d.requestType == "StopRecord")
                            {
                                if (message.d.requestStatus.result)
                                {
                                    IsRecording = false;
                                    _stopAfterStart = false;
                                    _obsOutPath = message.d.responseData.outputPath;
#if GODOT
                                    MajDebug.LogInfo("OBS", "Recording saved.");
#else
                                    MajDebug.LogInfo("[OBS] Record Saved To " + message.d.responseData.outputPath);
#endif
                                }
                                else
                                {
                                    MajDebug.LogInfo("[OBS] Stop Record Failed.");
                                }
                                Interlocked.Exchange(ref _stopPending, 0);
                                RetryStop();
                            }
                            break;
                        }
                    case 5:
                        {
                            if (message.d.eventType == "RecordStateChanged" && message.d.eventData.outputState == "OBS_WEBSOCKET_OUTPUT_STARTED")
                            {
                                _outputStarted = true;
                                RetryStop();
                            }
                            //we move the file after record finishs
                            if (message.d.eventType == "RecordStateChanged" && message.d.eventData.outputState == "OBS_WEBSOCKET_OUTPUT_STOPPED")
                            {
                                MajDebug.LogInfo("[OBS] Moving video to game dir");
                                var timestamp = $"{DateTime.Now:yyyy-MM-dd_HH_mm_ss}";
                                var outputName = $"{_name}_{timestamp}.mp4";
                                var outputDirectory = MajEnv.RecordOutputsDirectory;
                                var recording = FileSystem.File.Open(_obsOutPath);
                                if (ReferenceEquals(recording.FileSystem, outputDirectory.FileSystem))
                                {
                                    FileSystem.File.Move(recording.Location, outputDirectory.Location, outputName);
                                }
                                else
                                {
                                    // OBS writes a native file; an output directory on another backend needs a copy before the source is removed.
                                    recording.CopyTo(outputDirectory, outputName);
                                    recording.Delete();
                                }
                            }

                            break;
                        }
                    default:
                        {
                            break;
                        }
                }
            }
            catch (Exception ex)
            {
                MajDebug.LogException(ex);
            }
        }

        #region WebSocketMessageClass
        public class RequestStatus
        {
            public int code { get; set; }
            public bool result { get; set; }
        }

        public class ResponseData
        {
            public string outputPath { get; set; }
        }

        public class EventData
        {
            public bool outputActive { get; set; }
            public string outputPath { get; set; }
            public string outputState { get; set; }
        }

        public class Event
        {
            public EventData eventData { get; set; }
            public int eventIntent { get; set; }
            public string eventType { get; set; }
        }

        public class DData
        {
            public string obsWebSocketVersion { get; set; }
            public int rpcVersion { get; set; }
            public int negotiatedRpcVersion { get; set; }
            public string requestId { get; set; }
            public RequestStatus requestStatus { get; set; }
            public string requestType { get; set; }
            public EventData eventData { get; set; }
            public ResponseData responseData { get; set; }
            public int eventIntent { get; set; }
            public string eventType { get; set; }
        }

        public class ReceivedMessage
        {
            public DData d { get; set; }
            public int op { get; set; }
            public override string ToString() => Serializer.Json.Serialize(this);
        }
        #endregion
    }
}
