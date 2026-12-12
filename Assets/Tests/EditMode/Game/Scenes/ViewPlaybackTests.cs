using MajdataPlay.Scenes.View;
using MajdataPlay.Scenes.View.Types;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using WebSocketSharp;
using WebSocketSharp.Server;

#nullable enable
namespace MajdataPlay.Tests.Game.Scenes
{
    /// <summary>Checks preview transport math and heartbeat scheduling without loading the View scene.</summary>
    public sealed class ViewPlaybackTests
    {
        /// <summary>Checks that only elapsed time is scaled and a resume keeps the same chart position.</summary>
        /// <param name="speed">Playback rate to use before and after pausing.</param>
        /// <param name="offset">Audio position of the first chart second.</param>
        [TestCase(0.5f, 2f)]
        [TestCase(1f, 0f)]
        [TestCase(2f, 0f)]
        [TestCase(2f, -1.5f)]
        public void ChartTime_RespectsSeekAndResume(float speed, float offset)
        {
            const double start = 30d;
            const double elapsed = 4d;
            var pausedAudio = start + elapsed * speed;
            var pausedChart = ViewManager.GetChartTime(start, elapsed, speed, offset);

            Assert.That(ViewManager.GetChartTime(start, 0d, speed, offset), Is.EqualTo(start - offset));
            Assert.That(pausedChart, Is.EqualTo(pausedAudio - offset));
            Assert.That(ViewManager.GetChartTime(pausedAudio, 0d, speed, offset), Is.EqualTo(pausedChart));
            Assert.That(ViewManager.GetChartTime(pausedAudio, 1d, speed, offset), Is.EqualTo(pausedChart + speed));
        }

        /// <summary>Checks two clients share one broadcast and disconnecting does not leave a sender behind.</summary>
        [Test]
        public void Heartbeat_BroadcastsOncePerInterval()
        {
            using var objects = new TestObjects();
            var owner = objects.Add<WsServer>();
            var address = $"ws://127.0.0.1:{GetLoopbackPort()}";
            var server = new WebSocketServer(address);
            server.AddWebSocketService<MajdataWsService>("/majdata");
            PrivateMember.SetField(owner, "_webSocket", server);
            var first = new ConcurrentQueue<string>();
            var second = new ConcurrentQueue<string>();
            try
            {
                server.Start();
                using var a = new WebSocket(address + "/majdata");
                using var b = new WebSocket(address + "/majdata");
                a.OnMessage += (_, e) => first.Enqueue(e.Data);
                b.OnMessage += (_, e) => second.Enqueue(e.Data);
                a.Connect();
                b.Connect();
                Assert.That(SpinWait.SpinUntil(() => server.WebSocketServices["/majdata"].Sessions.Count == 2, 3000), Is.True);

                owner.BroadcastHeartbeatIfDue(10d);
                owner.BroadcastHeartbeatIfDue(10.9d);
                Assert.That(SpinWait.SpinUntil(() => first.Count >= 1 && second.Count >= 1, 3000), Is.True);
                b.Close();
                owner.BroadcastHeartbeatIfDue(11d);
                Assert.That(SpinWait.SpinUntil(() => first.Count >= 2, 3000), Is.True);
                Assert.That(first.Count, Is.EqualTo(2));
                Assert.That(second.Count, Is.EqualTo(1));
                foreach (var message in first)
                {
                    Assert.That((string?)JObject.Parse(message)["responseType"], Is.EqualTo(nameof(MajWsResponseType.Heartbeat)));
                }
            }
            finally
            {
                server.Stop();
                PrivateMember.SetField(owner, "_webSocket", null);
            }
        }

        /// <summary>Obtains a temporary local port without binding the real preview service address.</summary>
        /// <returns>An ephemeral IPv4 loopback port.</returns>
        /// <exception cref="SocketException">The local listener cannot start.</exception>
        private static int GetLoopbackPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                listener.Start();
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }
    }
}
