#nullable enable
using MajdataPlay.Diagnostics;
using MajdataPlay.Recording;
using NUnit.Framework;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Threading;
using WebSocketSharp;
using WebSocketSharp.Server;

namespace MajdataPlay.Tests.Game.Misc.Recording
{
    /// <summary>Checks that OBS is not left recording when a take ends before its start was acknowledged.</summary>
    public sealed class ObsRecorderStopTests
    {
        /// <summary>Successful answer to a start request.</summary>
        private const string Started = "{\"op\":7,\"d\":{\"requestType\":\"StartRecord\",\"requestStatus\":{\"result\":true}}}";
        /// <summary>Rejected start request.</summary>
        private const string StartFailed = "{\"op\":7,\"d\":{\"requestType\":\"StartRecord\",\"requestStatus\":{\"result\":false}}}";
        /// <summary>Answer to a stop request that found no active output.</summary>
        private const string StopFailed = "{\"op\":7,\"d\":{\"requestType\":\"StopRecord\",\"requestStatus\":{\"result\":false}}}";
        /// <summary>Successful answer to a stop request.</summary>
        private const string Stopped = "{\"op\":7,\"d\":{\"requestType\":\"StopRecord\",\"requestStatus\":{\"result\":true},\"responseData\":{\"outputPath\":\"take.mp4\"}}}";
        /// <summary>Event published when the output is running.</summary>
        private const string OutputStarted = "{\"op\":5,\"d\":{\"eventType\":\"RecordStateChanged\",\"eventData\":{\"outputState\":\"OBS_WEBSOCKET_OUTPUT_STARTED\"}}}";
        /// <summary>First message of OBS on every connection.</summary>
        private const string Hello = "{\"op\":0,\"d\":{\"rpcVersion\":1}}";
        /// <summary>Answer to the authentication request.</summary>
        private const string Identified = "{\"op\":2,\"d\":{\"negotiatedRpcVersion\":1}}";
        /// <summary>Longest wait for a loopback message.</summary>
        private const int Timeout = 5000;

        /// <summary>Loopback server on an ephemeral port.</summary>
        private WebSocketServer _server = null!;
        /// <summary>Server side of the recorder's connection.</summary>
        private ObsServerBehavior _obs = null!;
        /// <summary>Client transport installed into the recorder.</summary>
        private WebSocket _socket = null!;
        /// <summary>Recorder created without connecting to the default OBS port.</summary>
        private OBSRecorder _recorder = null!;

        /// <summary>Connects an identified recorder to the loopback server.</summary>
        [SetUp]
        public void SetUp()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            _obs = new ObsServerBehavior();
            _server = new WebSocketServer(IPAddress.Loopback, port);
            _server.AddWebSocketService("/", () => _obs);
            _server.Start();
            _recorder = (OBSRecorder)FormatterServices.GetUninitializedObject(typeof(OBSRecorder));
            _socket = InstallSocket(port, "/");
            _socket.Connect();
            Assert.That(SpinWait.SpinUntil(() => _obs.IsReady, Timeout), Is.True, "The session did not open");
            _recorder.IsConnected = true;
        }

        /// <summary>Checks that a greeting received while the connection opens does not end it.</summary>
        [Test]
        public void Connect_WhenServerGreetsAtOnce_ReceivesEveryMessage()
        {
            _socket.Close();
            var obs = new ObsServerBehavior
            {
                Greeting = Hello
            };
            _server.AddWebSocketService("/greeting", () => obs);
            _socket = InstallSocket(_server.Port, "/greeting");
            var received = new BlockingCollection<string>();
            _socket.OnMessage += (_, message) => received.Add(message.Data);
            // The greeting arrives before the library finishes opening the client.
            _socket.OnOpen += (_, _) => Thread.Sleep(200);

            PrivateMember.Invoke(_recorder, "Connect");
            Assert.That(SpinWait.SpinUntil(() => obs.IsReady, Timeout), Is.True, "The session did not open");
            PrivateMember.Invoke(_recorder, "Authenticate");
            Assert.That(obs.Requests.TryTake(out _, Timeout), Is.True, "No request arrived");
            obs.Reply(Identified);

            Assert.That(SpinWait.SpinUntil(() => received.Count == 2, Timeout), Is.True, "A message was lost");
            Assert.That(received, Is.EqualTo(new[] { Hello, Identified }));
            Assert.That(_recorder.IsConnected, Is.True);
        }

        /// <summary>Closes both ends of the loopback connection.</summary>
        [TearDown]
        public void TearDown()
        {
            GC.SuppressFinalize(_recorder);
            _socket.Close();
            _server.Stop();
        }

        /// <summary>Checks that a stop during the start is sent at once and only once when OBS accepts it.</summary>
        [Test]
        public void StopRecord_BeforeAcknowledgement_StopsThePendingTake()
        {
            _recorder.StartRecord();
            AssertRequest("StartRecord");
            _recorder.StopRecord();
            _recorder.StopRecord();
            AssertRequest("StopRecord");

            _obs.Reply(Started);
            _obs.Reply(Stopped);
            _obs.Reply(OutputStarted);

            AssertNoRequest();
            Assert.That(_recorder.IsRecording, Is.False);
        }

        /// <summary>Checks that a stop rejected during the start is repeated once the output runs.</summary>
        /// <param name="eventFirst">Whether the state event overtakes the rejection.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void StopRecord_RejectedWhileStarting_IsRepeatedOnce(bool eventFirst)
        {
            _recorder.StartRecord();
            AssertRequest("StartRecord");
            _recorder.StopRecord();
            AssertRequest("StopRecord");

            _obs.Reply(Started);
            _obs.Reply(eventFirst ? OutputStarted : StopFailed);
            _obs.Reply(eventFirst ? StopFailed : OutputStarted);
            _recorder.WaitForPendingStart(TimeSpan.FromMilliseconds(Timeout));

            AssertRequest("StopRecord");
            _obs.Reply(StopFailed);
            AssertNoRequest();
        }

        /// <summary>Checks that a rejected start leaves nothing to stop or wait for.</summary>
        [Test]
        public void StopRecord_AfterRejectedStart_SendsNothing()
        {
            _recorder.StartRecord();
            AssertRequest("StartRecord");
            _obs.Reply(StartFailed);
            Assert.That(SpinWait.SpinUntil(() => !PrivateMember.GetField<bool>(_recorder, "_startPending"), Timeout), Is.True);

            _recorder.StopRecord();
            _recorder.WaitForPendingStart(TimeSpan.Zero);

            AssertNoRequest();
        }

        /// <summary>Checks that losing the connection is only reported while OBS holds a take.</summary>
        /// <param name="recording">Whether a take was requested.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void Close_DuringTake_LogsWarning(bool recording)
        {
            if (recording)
            {
                _recorder.StartRecord();
                AssertRequest("StartRecord");
            }
            var previous = PrivateMember.GetStaticField<TextWriter?>(typeof(MajDebug), "s_logWriter");
            using var output = new StringWriter();
            MajDebug.SetLogWriter(output, false);
            try
            {
                _obs.CloseSession();
                Assert.That(SpinWait.SpinUntil(() => !_recorder.IsConnected, Timeout), Is.True);
                MajDebug.FlushLog();
            }
            finally
            {
                MajDebug.SetLogWriter(previous, false);
            }
            Assert.That(output.ToString().Contains("The connection closed during a recording"), Is.EqualTo(recording));
        }

        /// <summary>Installs a client transport into the recorder without connecting it.</summary>
        /// <param name="port">Port of the loopback server.</param>
        /// <param name="path">Path of the service.</param>
        /// <returns>The installed transport.</returns>
        private WebSocket InstallSocket(int port, string path)
        {
            var socket = new WebSocket($"ws://127.0.0.1:{port}{path}");
            PrivateMember.SetField(_recorder, "_webSocket", socket);
            socket.OnMessage += (sender, message) => PrivateMember.Invoke(_recorder, "OnMessageReceived", sender, message);
            socket.OnClose += (sender, close) => PrivateMember.Invoke(_recorder, "OnClosed", sender, close);
            return socket;
        }

        /// <summary>Reads the next request of the recorder.</summary>
        /// <param name="type">Expected request type.</param>
        private void AssertRequest(string type)
        {
            Assert.That(_obs.Requests.TryTake(out var request, Timeout), Is.True, "No request arrived");
            Assert.That(request, Does.Contain(type));
        }

        /// <summary>Checks that the recorder stays silent after processing all earlier messages.</summary>
        private void AssertNoRequest()
        {
            Assert.That(_obs.Requests.TryTake(out var request, 200), Is.False, request);
        }
    }
}
