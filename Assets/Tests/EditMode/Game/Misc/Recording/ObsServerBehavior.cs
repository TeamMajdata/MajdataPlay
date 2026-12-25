#nullable enable
using System.Collections.Concurrent;
using WebSocketSharp;
using WebSocketSharp.Server;

namespace MajdataPlay.Tests.Game.Misc.Recording
{
    /// <summary>Collects requests on a loopback endpoint and only answers when a test asks for it.</summary>
    internal sealed class ObsServerBehavior : WebSocketBehavior
    {
        /// <summary>Gets the received messages in transport order.</summary>
        internal BlockingCollection<string> Requests { get; } = new();

        /// <summary>Gets the message sent as soon as a client connects, or null to stay silent.</summary>
        internal string? Greeting { get; init; }

        /// <summary>Gets whether the library finished opening the session, so that it accepts messages on every runtime.</summary>
        internal bool IsReady => State == WebSocketState.Open && !PrivateMember.GetField<bool>(Context.WebSocket, "_inMessage");

        /// <summary>Sends a message to the recorder.</summary>
        /// <param name="json">Text frame.</param>
        internal void Reply(string json)
        {
            Send(json);
        }

        /// <summary>Closes the session like an exiting OBS process.</summary>
        internal void CloseSession()
        {
            Sessions.CloseSession(ID);
        }

        /// <inheritdoc/>
        protected override void OnOpen()
        {
            if (Greeting != null)
            {
                Send(Greeting);
            }
        }

        /// <inheritdoc/>
        protected override void OnMessage(MessageEventArgs e)
        {
            Requests.Add(e.Data);
        }
    }
}
