#nullable enable
using Godot;
using MajdataPlay.IO;
using System;
using System.Collections.Generic;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Owns the source editor listener and loaded media for the lifetime of View mode.</summary>
    internal sealed class ViewHost : IDisposable
    {
        /// <summary>Local Majdata editor socket, independent of the current settings or view canvas.</summary>
        private readonly TcpServer _listener = new();

        /// <summary>Live clients serviced on the Godot thread.</summary>
        private readonly List<ViewConnection> _connections = new();

        /// <summary>Gets the listener startup result, including an unavailable editor port.</summary>
        internal Error Status { get; }

        /// <summary>Gets the decoded local editor track until the next Load request.</summary>
        internal AudioSampleWrap? Track { get; private set; }

        /// <summary>Gets the current editor cover, if supplied.</summary>
        internal Texture2D? Cover { get; private set; }

        /// <summary>Gets the current source movie path, reopened when the video surface changes.</summary>
        internal string? Movie { get; private set; }

        /// <summary>Binds the original editor endpoint only when View mode first opens.</summary>
        internal ViewHost()
        {
            Status = _listener.Listen(8083, "127.0.0.1");
        }

        /// <summary>Takes ownership of one completed media load after the old player has stopped.</summary>
        /// <param name="track">Current source audio, already decoded by the existing reader.</param>
        /// <param name="cover">Optional image owned by this host.</param>
        /// <param name="movie">Optional local video source.</param>
        internal void Replace(AudioSampleWrap track, Texture2D? cover, string? movie)
        {
            Track?.Dispose();
            Cover?.Dispose();
            Track = track;
            Cover = cover;
            Movie = movie;
        }

        /// <summary>Advances the loopback transport and heartbeats even while the settings panel is active.</summary>
        /// <param name="delta">Elapsed frame time in seconds.</param>
        internal void Poll(double delta)
        {
            if (Status != Error.Ok)
            {
                return;
            }
            if (_listener.IsConnectionAvailable())
            {
                _connections.Add(new ViewConnection(_listener.TakeConnection()));
            }
            for (var i = _connections.Count - 1; i >= 0; i--)
            {
                if (!_connections[i].Poll(delta))
                {
                    _connections[i].Dispose();
                    _connections.RemoveAt(i);
                }
            }
        }

        /// <summary>Releases client streams and editor assets on application exit.</summary>
        public void Dispose()
        {
            foreach (var connection in _connections)
            {
                connection.Dispose();
            }
            _connections.Clear();
            _listener.Stop();
            _listener.Dispose();
            Track?.Dispose();
            Cover?.Dispose();
        }
    }
}
