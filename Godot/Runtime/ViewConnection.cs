#nullable enable
using Godot;
using MajdataPlay.Scenes.View;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Transports the original editor requests over a loopback Godot WebSocket.</summary>
    internal sealed class ViewConnection : IDisposable
    {
        /// <summary>Original JSON dispatcher and response types.</summary>
        private readonly MajdataWsService _service;

        /// <summary>Connection negotiated by the Godot TCP listener.</summary>
        private readonly WebSocketPeer _peer = new();

        /// <summary>Requests still running. The source handler returns at its first await, so a Load never blocks State.</summary>
        private readonly List<Task> _requests = new();

        /// <summary>Seconds until the next source heartbeat.</summary>
        private double _heartbeat;

        /// <summary>Whether the WebSocket handshake is complete.</summary>
        private bool _connected;

        /// <summary>Stops replies after the peer or scene has closed.</summary>
        private bool _closed;

        /// <summary>Accepts a local chart editor connection.</summary>
        /// <param name="stream">A loopback stream accepted by the service.</param>
        internal ViewConnection(StreamPeerTcp stream)
        {
            _service = new MajdataWsService(Send);
            _peer.InboundBufferSize = 16 * 1024 * 1024;
            if (_peer.AcceptStream(stream) != Error.Ok)
            {
                _closed = true;
            }
        }

        /// <summary>Queues a reply on the main thread if the editor is still connected.</summary>
        /// <param name="message">Serialized source response.</param>
        private void Send(string message)
        {
            if (!_closed && _peer.GetReadyState() == WebSocketPeer.State.Open)
            {
                _peer.SendText(message);
            }
        }

        /// <summary>Advances the WebSocket and starts every received request in arrival order.</summary>
        /// <param name="delta">Time since the previous host update.</param>
        /// <returns>True while the connection should remain in the active list.</returns>
        internal bool Poll(double delta)
        {
            if (_closed)
            {
                return false;
            }
            _peer.Poll();
            var state = _peer.GetReadyState();
            if (state != WebSocketPeer.State.Open)
            {
                return state != WebSocketPeer.State.Closed;
            }
            if (!_connected)
            {
                var url = _peer.GetRequestedUrl();
                var path = Uri.TryCreate(url, UriKind.Absolute, out var parsed) ? parsed.AbsolutePath : url;
                if (path != "/majdata")
                {
                    _peer.Close(1008, "Unknown editor service.");
                    return false;
                }
                _connected = true;
            }
            _heartbeat -= delta;
            if (_heartbeat <= 0)
            {
                Send(MajdataWsService.GetSummaryJson());
                _heartbeat = 1;
            }
            while (_peer.GetAvailablePacketCount() > 0)
            {
                _requests.Add(_service.OnMessage(Encoding.UTF8.GetString(_peer.GetPacket())));
            }
            for (var i = _requests.Count - 1; i >= 0; i--)
            {
                if (!_requests[i].IsCompleted)
                {
                    continue;
                }
                if (_requests[i].Exception is { } error)
                {
                    Diagnostics.MajDebug.LogException(nameof(ViewConnection), error.GetBaseException());
                    return false;
                }
                _requests.RemoveAt(i);
            }
            return true;
        }

        /// <summary>Releases the loopback stream and drops any subsequent replies.</summary>
        public void Dispose()
        {
            _closed = true;
            if (_peer.GetReadyState() == WebSocketPeer.State.Open)
            {
                _peer.Close();
            }
            _peer.Dispose();
        }
    }
}
