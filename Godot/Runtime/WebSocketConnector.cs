#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using WebSocketSharp;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Opens websocket-sharp clients on .NET, where the library cannot deliver a message that arrives while it opens.</summary>
    /// <remarks>
    /// The library passes such a message to Delegate.BeginInvoke, which only Mono implements. OBS greets every client at once.
    /// </remarks>
    internal static class WebSocketConnector
    {
        /// <summary>Selects the private members of the library.</summary>
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>Lock of the received messages.</summary>
        private static readonly FieldInfo s_gate = FindField("_forMessageEventQueue");

        /// <summary>Received messages which were not raised yet.</summary>
        private static readonly FieldInfo s_messages = FindField("_messageEventQueue");

        /// <summary>Raises the received messages in order unless another thread does so.</summary>
        private static readonly MethodInfo s_raise = typeof(WebSocket).GetMethod("message", Members, null, Type.EmptyTypes, null)
            ?? throw new MissingMethodException(nameof(WebSocket), "message");

        /// <summary>Connects a client and raises early messages after the connection is open.</summary>
        /// <param name="socket">A client that is not connected.</param>
        internal static void Connect(WebSocket socket)
        {
            var gate = s_gate.GetValue(socket)!;
            var messages = (Queue<MessageEventArgs>)s_messages.GetValue(socket)!;
            var early = Array.Empty<MessageEventArgs>();
            // The library raises this event on the calling thread, right before it looks for early messages.
            // Holding its lock until Connect returns keeps the queue empty for that check.
            EventHandler hold = (_, _) =>
            {
                Monitor.Enter(gate);
                early = messages.ToArray();
                messages.Clear();
            };
            socket.OnOpen += hold;
            try
            {
                socket.Connect();
            }
            finally
            {
                socket.OnOpen -= hold;
                if (Monitor.IsEntered(gate))
                {
                    foreach (var message in early)
                    {
                        messages.Enqueue(message);
                    }
                    Monitor.Exit(gate);
                }
            }
            s_raise.Invoke(socket, null);
        }

        /// <summary>Finds a private field of the library.</summary>
        /// <param name="name">Name of the field.</param>
        /// <returns>The field.</returns>
        /// <exception cref="MissingFieldException">The library has no such field.</exception>
        private static FieldInfo FindField(string name)
        {
            return typeof(WebSocket).GetField(name, Members) ?? throw new MissingFieldException(nameof(WebSocket), name);
        }
    }
}
