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
        protected override void OnMessage(MessageEventArgs e)
        {
            Requests.Add(e.Data);
        }
    }
}
