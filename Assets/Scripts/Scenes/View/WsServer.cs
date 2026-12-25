using MajdataPlay.Diagnostics;
using MajdataPlay.Scenes.View.Types;
using MajdataPlay.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#if !GODOT
using WebSocketSharp;
using WebSocketSharp.Server;
#endif

#nullable enable
namespace MajdataPlay.Scenes.View
{
#if GODOT
    /// <summary>Adapts the source Majdata editor protocol to the host's loopback WebSocket transport.</summary>
    internal sealed class MajdataWsService
    {
        /// <summary>The connection that owns these replies.</summary>
        private readonly Action<string> Send;

        /// <summary>Attaches the source request dispatcher to a connection shared across view scene changes.</summary>
        /// <param name="send">Transport for serialized responses.</param>
        internal MajdataWsService(Action<string> send)
        {
            Send = send;
        }
#else
    internal class WsServer: MajComponent
    {
        WebSocketServer _webSocket;
        int _httpPort = 8013;
        readonly CancellationTokenSource _cts = new();
        ViewManager _viewManager;
        protected override void Awake()
        {
            if (Majdata<WsServer>.Instance is not null) { 
                Destroy(this.gameObject);
                return;
            }
            base.Awake();
            Majdata<WsServer>.Instance = this;
            DontDestroyOnLoad(GameObject);
        }

        void Start()
        {
            _viewManager = Majdata<ViewManager>.Instance!;
            _webSocket = new WebSocketServer("ws://127.0.0.1:8083");
            _webSocket.AddWebSocketService<MajdataWsService>("/majdata");
            _webSocket.Start();
        }

        void OnDestroy()
        {
            if (_webSocket is not null)
            {
                _webSocket.RemoveWebSocketService("/majdata");
                _webSocket.Stop();
            }
        }
    }
    public class MajdataWsService : WebSocketBehavior, IDisposable
    {
        readonly CancellationTokenSource _cts = new();
#endif
        /// <summary>Gets the current editor scene, which can be absent while editing settings.</summary>
        private ViewManager? _viewManager => Majdata<ViewManager>.Instance;

        readonly static JsonSerializerSettings JSON_READER_OPTIONS = new()
        {
            Converters =
            {
                new StringEnumConverter()
            }
        };
#if !GODOT
        public MajdataWsService()
        {
            Task.Factory.StartNew(() =>
            {
                while (true)
                {
                    _cts.Cancel();
                    try
                    {
                        if (Sessions is null)
                            continue;
                        string json = GetSummaryJson();
                        Sessions.Broadcast(json);
                    }
                    catch (Exception e)
                    {
                        if (e is InvalidOperationException)
                        {
                            _cts.Cancel();
                            break;
                        }
                        MajDebug.LogException(e);
                    }
                    finally
                    {
                        Thread.Sleep(1000);
                    }
                }

            }, TaskCreationOptions.LongRunning);
        }

#endif
        /// <summary>Serializes the source editor's periodic state message.</summary>
        /// <returns>A heartbeat with the active playback summary.</returns>
        internal static string GetSummaryJson()
        {
            var rsp = new MajWsResponseBase()
            {
                responseType = MajWsResponseType.Heartbeat,
                responseData = ViewManager.Summary
            };
            var json = Serializer.Json.Serialize(rsp, JSON_READER_OPTIONS);
            return json;
        }

#if GODOT
        /// <summary>Dispatches a UTF-8 message received on the main thread.</summary>
        /// <param name="json">The original Majdata request envelope.</param>
        /// <returns>Completion of the request and associated reply.</returns>
        internal async Task OnMessage(string json)
        {
            if (_viewManager == null)
            {
                return;
            }
            try
            {
#else
        public void Dispose()
        {
            _cts.Cancel();
        }
        protected override async void OnMessage(MessageEventArgs e)
        {
            if (_viewManager is null) return;
            try
            {
                var json = string.Empty;
                if (e.IsText)
                {
                    json = e.Data;
                }
                else if(e.IsBinary)
                {
                    json = Encoding.UTF8.GetString(e.RawData);
                }
                else
                {
                    return;
                }
#endif
                if(!Serializer.Json.TryDeserialize<MajWsRequestBase?>(json, out var r,out var ee, JSON_READER_OPTIONS) || 
                    r is null)
                {
                    MajDebug.LogError($"WebSocket request parse error: {ee?.Message ?? "Unknown error"}");
                    Error("Wrong Fromat");
                    return;
                }
                var req = (MajWsRequestBase)r; 
                var payloadjson = req.requestData?.ToString() ?? string.Empty;
                switch (req.requestType)
                {
                    case MajWsRequestType.Load:
                        {
                            var isValid = Serializer.Json.TryDeserialize<MajWsRequestLoad?>(payloadjson, out var p, out ee) |
                                          Serializer.Json.TryDeserialize<MajWsRequestLoadBinary?>(payloadjson, out var pBinary, out ee);
                            isValid = isValid && (p is not null || pBinary is not null);
                            if (!isValid) 
                            {
                                MajDebug.LogError($"WebSocket request parse error: {ee?.Message ?? "Unknown error"}");
                                Error("Wrong Fromat");
                                return; 
                            }
                            if(p is not null)
                            {
                                var payload = (MajWsRequestLoad)p;
                                await _viewManager.LoadAssests(payload.TrackPath, payload.ImagePath, payload.VideoPath);
                                Response(MajWsResponseType.LoadOk, ViewManager.Summary);
                            }
                            /*else if(pBinary is not null)
                            {
                                var payload = (MajWsRequestLoadBinary)pBinary;
                                await _viewManager.LoadAssests(payload.Track, payload.Image, payload.Video);
                                Response(MajWsResponseType.Ok, ViewManager.Summary);
                            }*/
                        }
                        break;
/*                    case MajWsRequestType.Parse:
                        {
                            if (!Serializer.Json.TryDeserialize<MajWsRequestParse?>(payloadjson, out var p) || p is null)
                            {
                                Error("Wrong Fromat");
                                return;
                            }
                            var payload = (MajWsRequestParse)p;
                            _viewManager.Offset = (float)payload.Offset;
                            await _viewManager.ParseAndLoadChartAsync(payload.StartAt, payload.SimaiFumen);
                            Response(MajWsResponseType.Ok, ViewManager.Summary);
                        }
                        break;*/
                    case MajWsRequestType.Play:
                        {
                            if (!Serializer.Json.TryDeserialize<MajWsRequestPlay?>(payloadjson, out var p, out ee) || p is null)
                            {
                                MajDebug.LogError($"WebSocket request parse error: {ee?.Message ?? "Unknown error"}");
                                Error("Wrong Fromat");
                                return;
                            }
                            var payload = (MajWsRequestPlay)p;
                            _viewManager.Offset = (float)payload.Offset;
                            await _viewManager.ParseAndLoadChartAsync(payload.StartAt, payload.SimaiFumen);
                            await _viewManager.PlayAsync(payload.Speed);
                            Response(MajWsResponseType.PlayStarted, ViewManager.Summary);
                        }
                        break;
                    case MajWsRequestType.Resume:
                        {
                            await _viewManager.PlayAsync();
                            Response(MajWsResponseType.PlayResumed, ViewManager.Summary);
                        }
                        break;
                    case MajWsRequestType.Pause:
                        {
                            await _viewManager.PauseAsync();
                            Response(MajWsResponseType.PlayPaused, ViewManager.Summary);
                        }
                        break;
                    case MajWsRequestType.Stop:
                        {
                            await _viewManager.StopAsync();
                            Response(MajWsResponseType.PlayStopped, ViewManager.Summary);
                        }
                        break;
                    //TODO: Status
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
#if GODOT
            catch (OperationCanceledException) when (_viewManager == null)
            {
                // Closing the canvas cancels requests without terminating the editor connection.
            }
#endif
            catch(Exception ex)
            {
                Error(ex);
                MajDebug.LogException(ex);
            }
        }
        void Error<T>(T exception) where T : Exception
        {
            Response(MajWsResponseType.Error, exception.ToString());
        }
        void Error(string errMsg)
        {
            Response(MajWsResponseType.Error, errMsg);
        }
        void Response(MajWsResponseType type = MajWsResponseType.Ok, object? data = null) 
        {
            var rsp = new MajWsResponseBase()
            {
                responseType = type,
                responseData = data
            };
            var json = Serializer.Json.Serialize(rsp, JSON_READER_OPTIONS);
            Send(json);
        }
    }
}
