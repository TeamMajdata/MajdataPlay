#nullable enable
using System;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Holds encoded dashboard artwork until the bridge accepted it. The final cover and density graph are encoded
    /// while the game's textures still exist, so a failed delivery can be retried on the result scenes. The class has
    /// no Unity dependency so that tests can run it directly.
    /// </summary>
    internal sealed class DashboardArtworkQueue
    {
        /// <summary>The artwork slot of the song cover.</summary>
        public const int Cover = 0;
        /// <summary>The artwork slot of the density graph.</summary>
        public const int Graph = 1;

        /// <summary>The encoded PNG waiting for each slot, or null.</summary>
        private readonly byte[]?[] _pending = new byte[]?[2];
        /// <summary>Records whether the dashboard artwork must be cleared before anything else is sent.</summary>
        private bool _clearPending;

        /// <summary>Gets whether a clear or an image waits for delivery.</summary>
        public bool HasWork => _clearPending || _pending[Cover] is not null || _pending[Graph] is not null;

        /// <summary>
        /// Drops every retained image and clears the dashboard artwork, for a new game or after leaving the results.
        /// </summary>
        public void Reset()
        {
            _pending[Cover] = null;
            _pending[Graph] = null;
            _clearPending = true;
        }

        /// <summary>Retains an encoded image until it was delivered; a newer image replaces an undelivered one.</summary>
        /// <param name="kind">The slot: <see cref="Cover"/> or <see cref="Graph"/>.</param>
        /// <param name="png">The encoded PNG.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a slot.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="png"/> is null.</exception>
        public void Queue(int kind, byte[] png)
        {
            if (kind != Cover && kind != Graph)
            {
                throw new ArgumentOutOfRangeException(nameof(kind));
            }
            _pending[kind] = png ?? throw new ArgumentNullException(nameof(png));
        }

        /// <summary>Returns the image still waiting for a slot.</summary>
        /// <param name="kind">The slot: <see cref="Cover"/> or <see cref="Graph"/>.</param>
        /// <returns>The encoded PNG, or null when nothing waits.</returns>
        public byte[]? Pending(int kind)
        {
            return _pending[kind];
        }

        /// <summary>
        /// Sends a pending clear, then every pending image. Each entry is dropped only after the receiver took it, so an
        /// exception or a missing receiver keeps the remaining entries for the next attempt.
        /// </summary>
        /// <typeparam name="TBridge">The bridge type.</typeparam>
        /// <param name="bridge">The bridge to send through.</param>
        /// <param name="send">
        /// Sends one slot, where an empty array clears it, and returns whether a receiver took it; false when no
        /// dashboard is attached. May throw.
        /// </param>
        /// <returns>True when nothing is left to send; false when a receiver was missing and entries stay retained.</returns>
        public bool Deliver<TBridge>(TBridge bridge, Func<TBridge, int, byte[], bool> send)
        {
            if (_clearPending)
            {
                if (!send(bridge, Cover, Array.Empty<byte>()) || !send(bridge, Graph, Array.Empty<byte>()))
                {
                    return false;
                }
                _clearPending = false;
            }
            for (var kind = Cover; kind <= Graph; kind++)
            {
                var png = _pending[kind];
                if (png is null)
                {
                    continue;
                }
                if (!send(bridge, kind, png))
                {
                    return false;
                }
                _pending[kind] = null;
            }
            return true;
        }
    }
}
