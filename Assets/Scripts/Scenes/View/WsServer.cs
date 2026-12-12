using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.Scenes.View.Types;
using MajdataPlay.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System;
using System.Text;
using WebSocketSharp;
using WebSocketSharp.Server;

#nullable enable
namespace MajdataPlay.Scenes.View
{
    internal class WsServer : MajComponent
    {
        /// <summary>Path shared by the preview control service and its heartbeat.</summary>
        private const string SERVICE_PATH = "/majdata";

        /// <summary>Loopback server owned by the persistent component.</summary>
        private WebSocketServer? _webSocket;

        /// <summary>Next unscaled time at which the server may broadcast a state snapshot.</summary>
        private double _nextHeartbeatAt;

        protected override void Awake()
        {
            if (Majdata<WsServer>.Instance is not null)
            {
                Destroy(gameObject);
                return;
            }
            base.Awake();
            Majdata<WsServer>.Instance = this;
            DontDestroyOnLoad(GameObject);
        }

        private void Start()
        {
            _webSocket = new WebSocketServer("ws://127.0.0.1:8083");
            _webSocket.AddWebSocketService<MajdataWsService>(SERVICE_PATH);
            _webSocket.Start();
        }

        private void Update()
        {
            BroadcastHeartbeatIfDue(UnityEngine.Time.unscaledTimeAsDouble);
        }

        /// <summary>Queues at most one heartbeat for all connected clients each second.</summary>
        /// <param name="now">Unscaled time in seconds.</param>
        internal void BroadcastHeartbeatIfDue(double now)
        {
            if (now < _nextHeartbeatAt || _webSocket is not { IsListening: true })
            {
                return;
            }
            _nextHeartbeatAt = now + 1d;
            var sessions = _webSocket.WebSocketServices[SERVICE_PATH].Sessions;
            if (sessions.Count > 0)
            {
                // Take one consistent snapshot on the main thread. The server queues the network I/O.
                sessions.BroadcastAsync(MajdataWsService.GetSummaryJson(), null);
            }
        }

        private void OnDestroy()
        {
            if (ReferenceEquals(Majdata<WsServer>.Instance, this))
            {
                Majdata<WsServer>.Free();
            }
            _webSocket?.Stop();
            _webSocket = null;
        }
    }

    /// <summary>Processes requests for one preview connection. The server owns the heartbeat.</summary>
    public class MajdataWsService : WebSocketBehavior
    {
        /// <summary>Encodes request and response enums by name.</summary>
        private static readonly JsonSerializerSettings JSON_READER_OPTIONS = new()
        {
            Converters =
            {
                new StringEnumConverter()
            }
        };
        /// <summary>Serializes the current state once for every connected preview client.</summary>
        /// <returns>The JSON heartbeat message.</returns>
        internal static string GetSummaryJson()
        {
            var rsp = new MajWsResponseBase()
            {
                responseType = MajWsResponseType.Heartbeat,
                responseData = ViewManager.Summary
            };
            return Serializer.Json.Serialize(rsp, JSON_READER_OPTIONS);
        }

        /// <summary>Decodes a control request and dispatches it to the active scene on the main thread.</summary>
        /// <param name="e">Text or UTF-8 binary WebSocket message.</param>
        protected override async void OnMessage(MessageEventArgs e)
        {
            try
            {
                var json = string.Empty;
                if (e.IsText)
                {
                    json = e.Data;
                }
                else if (e.IsBinary)
                {
                    json = Encoding.UTF8.GetString(e.RawData);
                }
                else
                {
                    return;
                }
                if (!Serializer.Json.TryDeserialize<MajWsRequestBase?>(json, out var r, out var ee, JSON_READER_OPTIONS) ||
                    r is null)
                {
                    MajDebug.LogError($"WebSocket request parse error: {ee?.Message ?? "Unknown error"}");
                    Error("Invalid request format");
                    return;
                }
                var req = (MajWsRequestBase)r;
                var payloadjson = req.requestData?.ToString() ?? string.Empty;
                await UniTask.SwitchToMainThread();
                if (State != WebSocketState.Open)
                {
                    return;
                }
                var viewManager = Majdata<ViewManager>.Instance;
                if (viewManager == null)
                {
                    Error("View is unavailable");
                    return;
                }
                switch (req.requestType)
                {
                    case MajWsRequestType.Load:
                        {
                            if (!Serializer.Json.TryDeserialize<MajWsRequestLoad?>(payloadjson, out var p, out ee) ||
                                p is not MajWsRequestLoad payload || string.IsNullOrWhiteSpace(payload.TrackPath))
                            {
                                Error("Invalid load request");
                                return;
                            }
                            await viewManager.LoadAssests(payload.TrackPath, payload.ImagePath, payload.VideoPath);
                            Response(MajWsResponseType.LoadOk, ViewManager.Summary);
                        }
                        break;
                    case MajWsRequestType.Play:
                        {
                            if (!Serializer.Json.TryDeserialize<MajWsRequestPlay?>(payloadjson, out var p, out ee) || p is null)
                            {
                                MajDebug.LogError($"WebSocket request parse error: {ee?.Message ?? "Unknown error"}");
                                Error("Invalid request format");
                                return;
                            }
                            var payload = (MajWsRequestPlay)p;
                            await viewManager.ParseAndLoadChartAsync(payload.StartAt, payload.SimaiFumen, (float)payload.Offset);
                            ReplyToControl(await viewManager.PlayAsync(payload.Speed), MajWsResponseType.PlayStarted);
                        }
                        break;
                    case MajWsRequestType.Resume:
                        {
                            ReplyToControl(await viewManager.PlayAsync(), MajWsResponseType.PlayResumed);
                        }
                        break;
                    case MajWsRequestType.Pause:
                        {
                            ReplyToControl(await viewManager.PauseAsync(), MajWsResponseType.PlayPaused);
                        }
                        break;
                    case MajWsRequestType.Stop:
                        {
                            ReplyToControl(await viewManager.StopAsync(), MajWsResponseType.PlayStopped);
                        }
                        break;
                    case MajWsRequestType.State:
                        {
                            Response(MajWsResponseType.Ok, ViewManager.Summary);
                        }
                        break;
                    default:
                        Error("Not Supported");
                        break;
                }
            }
            catch (OperationCanceledException)
            {
                Error("Playback command cancelled");
            }
            catch (Exception ex)
            {
                MajDebug.LogException(ex);
                Error(ex.Message);
            }
        }
        /// <summary>Reports a successful transition only if the controller accepted the command.</summary>
        /// <param name="accepted">Result returned by the playback controller.</param>
        /// <param name="success">Response to use when the transition succeeded.</param>
        private void ReplyToControl(bool accepted, MajWsResponseType success)
        {
            if (accepted)
            {
                Response(success, ViewManager.Summary);
            }
            else
            {
                Error($"Playback command rejected in state {ViewManager.Summary.State}");
            }
        }

        /// <summary>Returns a rejected command to the requesting client.</summary>
        /// <param name="errMsg">Reason for the rejection.</param>
        private void Error(string errMsg)
        {
            Response(MajWsResponseType.Error, errMsg);
        }

        /// <summary>Queues a response without blocking the Unity thread on socket writes.</summary>
        /// <param name="type">Response code for the command.</param>
        /// <param name="data">Summary or error message sent to the caller.</param>
        private void Response(MajWsResponseType type, object data)
        {
            var rsp = new MajWsResponseBase()
            {
                responseType = type,
                responseData = data
            };
            SendResponseAsync(Serializer.Json.Serialize(rsp, JSON_READER_OPTIONS)).Forget();
        }

        /// <summary>Writes a response on a worker without relying on delegate BeginInvoke.</summary>
        /// <param name="json">Serialized response captured when the command completed.</param>
        /// <returns>An operation that completes after sending or detecting a closed client.</returns>
        private async UniTask SendResponseAsync(string json)
        {
            await UniTask.SwitchToThreadPool();
            try
            {
                if (State == WebSocketState.Open)
                {
                    Send(json);
                }
            }
            catch (InvalidOperationException) when (State != WebSocketState.Open)
            {
                // The client disconnected between the state check and the write.
            }
        }
    }
}
