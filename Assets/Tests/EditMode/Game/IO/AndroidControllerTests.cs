#nullable enable
using System;
using System.Collections.Generic;
using MajdataPlay.IO.AndroidController;
using MajdataPlay.Rendering;
using NUnit.Framework;

namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Verifies the platform-neutral Android USB controller helpers: controller frame merging, dashboard result
    /// retention, bridge backoff, artwork delivery and external display ownership.
    /// </summary>
    public class AndroidControllerTests
    {
        /// <summary>The native phone buffer width of the substitute display.</summary>
        private const int PhoneWidth = 1080;
        /// <summary>The native phone buffer height of the substitute display.</summary>
        private const int PhoneHeight = 2400;
        /// <summary>The native route epoch Java publishes when it binds an external surface.</summary>
        private const long BindEpoch = 1;
        /// <summary>The native route epoch Java publishes when the external surface is detached again.</summary>
        private const long DetachEpoch = 2;

        /// <summary>Checks that every physical touch bit merges its state and edge, and a held touch never repeats a tap.</summary>
        [Test]
        public void Frame_TouchBits_MergeStateAndSingleEdge()
        {
            for (var i = 0; i < AndroidControllerFrame.RawTouchCount; i++)
            {
                var touch = new bool[AndroidControllerFrame.RawTouchCount];
                var buttons = new bool[AndroidControllerFrame.ButtonStateCount];
                var touchClicks = new int[AndroidControllerFrame.RawTouchCount];
                var buttonClicks = new int[AndroidControllerFrame.ButtonClickCount];
                var other = (i + 1) % AndroidControllerFrame.RawTouchCount;
                touch[other] = true;
                AndroidControllerFrame.Merge(new long[] { 0, 1L << i, 0, 1L << i, 0 }, touch, buttons, touchClicks, buttonClicks);
                Assert.That(touch[i], Is.True);
                Assert.That(touch[other], Is.True, "merging ORs into existing states");
                Assert.That(touchClicks[i], Is.EqualTo(1));
                Array.Clear(touchClicks, 0, touchClicks.Length);
                AndroidControllerFrame.Merge(new long[] { 0, 1L << i, 0, 0, 0 }, touch, buttons, touchClicks, buttonClicks);
                Assert.That(touchClicks[i], Is.Zero, "a held physical touch does not repeat a tap");
            }
        }

        /// <summary>Checks that ring-button edges count at least once without inflating clicks already recorded.</summary>
        [Test]
        public void Frame_RingButtons_KeepLargerClickCount()
        {
            for (var i = 0; i < AndroidControllerFrame.ButtonClickCount; i++)
            {
                var touch = new bool[AndroidControllerFrame.RawTouchCount];
                var buttons = new bool[AndroidControllerFrame.ButtonStateCount];
                var touchClicks = new int[AndroidControllerFrame.RawTouchCount];
                var buttonClicks = new int[AndroidControllerFrame.ButtonClickCount];
                buttonClicks[i] = 2;
                AndroidControllerFrame.Merge(new long[] { 1L << i, 0, 1L << i, 0, 0 }, touch, buttons, touchClicks, buttonClicks);
                Assert.That(buttons[i], Is.True);
                Assert.That(buttonClicks[i], Is.EqualTo(2));
                Array.Clear(buttonClicks, 0, buttonClicks.Length);
                AndroidControllerFrame.Merge(new long[] { 1L << i, 0, 0, 0, 0 }, touch, buttons, touchClicks, buttonClicks);
                Assert.That(buttonClicks[i], Is.Zero, "a held button does not repeat a click");
            }
        }

        /// <summary>Checks that P1 maps to the P1 button by default, or to A4 with its click when the A4 flag is set.</summary>
        /// <param name="flags">The frame status flags.</param>
        /// <param name="target">The expected button index.</param>
        [TestCase(0L, 9)]
        [TestCase(8L, 3)]
        public void Frame_P1_MapsToSelectedButton(long flags, int target)
        {
            var buttons = new bool[AndroidControllerFrame.ButtonStateCount];
            var buttonClicks = new int[AndroidControllerFrame.ButtonClickCount];
            AndroidControllerFrame.Merge(new long[] { 256, 0, 256, 0, flags }, new bool[34], buttons, new int[34], buttonClicks);
            Assert.That(buttons[target], Is.True);
            Assert.That(buttons[target == 3 ? 9 : 3], Is.False);
            Assert.That(buttonClicks[3], Is.EqualTo(target == 3 ? 1 : 0));
        }

        /// <summary>Checks that malformed frames are ignored.</summary>
        [Test]
        public void Frame_Malformed_IsIgnored()
        {
            var touch = new bool[AndroidControllerFrame.RawTouchCount];
            AndroidControllerFrame.Merge(null, touch, new bool[12], new int[34], new int[8]);
            AndroidControllerFrame.Merge(new long[4], touch, new bool[12], new int[34], new int[8]);
            Assert.That(Array.IndexOf(touch, true), Is.LessThan(0));
        }

        /// <summary>
        /// Checks the 34-to-33 click folding: C1 and C2 fold into C by maximum, later sensors shift down by one, and
        /// physical index 33 lands on the last game sensor.
        /// </summary>
        [Test]
        public void Frame_SensorClicks_FoldC1AndC2()
        {
            var screenClicks = new int[34];
            screenClicks[17] = 1;
            var controllerClicks = new int[34];
            controllerClicks[16] = 1;
            controllerClicks[18] = 1;
            controllerClicks[33] = 1;
            var target = new int[AndroidControllerFrame.LogicalSensorCount];
            AndroidControllerFrame.AccumulateSensorClicks(screenClicks, new int[34], controllerClicks, target);
            Assert.That(target[16], Is.EqualTo(1), "C1 and C2 together are one click on C");
            Assert.That(target[17], Is.EqualTo(1), "physical 18 is game sensor 17");
            Assert.That(target[32], Is.EqualTo(1), "physical 33 is the last game sensor");
        }

        /// <summary>Checks that clicks take max(phone + mouse, controller) per index and add to existing counts.</summary>
        [Test]
        public void Frame_Clicks_TakeMaxOfPointerAndController()
        {
            var target = new int[AndroidControllerFrame.ButtonClickCount];
            target[1] = 1;
            AndroidControllerFrame.AccumulateButtonClicks(new[] { 1, 1, 0, 0, 0, 0, 0, 0 }, new[] { 1, 0, 0, 0, 0, 0, 0, 0 },
                new[] { 1, 1, 3, 0, 0, 0, 0, 0 }, target);
            Assert.That(target[0], Is.EqualTo(2), "two pointer clicks and one controller edge are two clicks");
            Assert.That(target[1], Is.EqualTo(2), "clicks add to those already recorded this frame");
            Assert.That(target[2], Is.EqualTo(3));
        }

        /// <summary>Checks that without controller input the sensor clicks equal the stock phone-plus-mouse sum.</summary>
        [Test]
        public void Frame_WithoutController_MatchesStockClicks()
        {
            var screenClicks = new int[34];
            var mouseClicks = new int[34];
            for (var i = 0; i < 34; i++)
            {
                screenClicks[i] = i % 3;
                mouseClicks[i] = i % 2;
            }
            var actual = new int[33];
            AndroidControllerFrame.AccumulateSensorClicks(screenClicks, mouseClicks, ReadOnlySpan<int>.Empty, actual);
            var expected = new int[33];
            for (var i = 0; i < 34; i++)
            {
                var clicked = screenClicks[i] + mouseClicks[i];
                if (i == 16)
                {
                    clicked = Math.Max(clicked, screenClicks[17] + mouseClicks[17]);
                    expected[16] += clicked;
                    i++;
                }
                else
                {
                    expected[i < 16 ? i : i - 1] += clicked;
                }
            }
            Assert.That(actual, Is.EqualTo(expected));
        }

        /// <summary>
        /// Checks that the final result is retained through the result scenes, that later samples cannot replace it, and
        /// that leaving the results or starting another game clears it.
        /// </summary>
        [Test]
        public void StatsRetention_FinalResult_RetainedThroughResultScenes()
        {
            var state = new DashboardStatsRetention<StatsRecord>();
            Assert.That(state.Advance(true, false, 10), Is.True);
            state.Capture(new StatsRecord(187), false);
            var final = new StatsRecord(188);
            state.Capture(final, true);
            state.Capture(new StatsRecord(0), false);
            Assert.That(state.Frame, Is.SameAs(final), "a later sample cannot replace the final result");
            Assert.That(state.Advance(true, false, 0), Is.False, "a zero ID during teardown keeps the record");
            for (var i = 0; i < 10; i++)
            {
                Assert.That(state.Advance(false, true, 0), Is.False);
                Assert.That(state.Frame, Is.SameAs(final));
                Assert.That(state.IsFinal, Is.True);
            }
            Assert.That(state.Advance(false, false, 0), Is.True, "leaving the results clears the record");
            Assert.That(state.Frame, Is.Null);
            Assert.That(state.Advance(true, false, 20), Is.True);
            state.Capture(new StatsRecord(7), false);
            Assert.That(state.Advance(true, false, 21), Is.True, "Game to Game retry starts a new record");
            Assert.That(state.Frame, Is.Null);
            state.Capture(new StatsRecord(8), false);
            Assert.That(state.Advance(false, true, 0), Is.True, "an incomplete game invents no result");
            Assert.That(state.Frame, Is.Null);
        }

        /// <summary>Checks the bounded backoff that keeps each bridge call group independent.</summary>
        [Test]
        public void Retry_FailuresBackOffAndRecover()
        {
            var retry = new AndroidControllerRetry(1f, 30f);
            Assert.That(retry.IsReady(0f), Is.True);
            Assert.That(retry.Fail(10f), Is.EqualTo(1f));
            Assert.That(retry.IsReady(10.5f), Is.False);
            Assert.That(retry.IsReady(11f), Is.True);
            Assert.That(retry.Fail(11f), Is.EqualTo(2f));
            Assert.That(retry.Fail(13f), Is.EqualTo(4f));
            for (var i = 0; i < 10; i++)
            {
                retry.Fail(20f);
            }
            Assert.That(retry.Fail(20f), Is.EqualTo(30f), "the delay is bounded");
            Assert.That(retry.Succeed(), Is.True);
            Assert.That(retry.Failures, Is.EqualTo(0));
            Assert.That(retry.IsReady(0f), Is.True);
            Assert.That(retry.Succeed(), Is.False);
            Assert.Throws<ArgumentOutOfRangeException>(() => new AndroidControllerRetry(0f, 1f));
        }

        /// <summary>Checks that two retry instances back off independently.</summary>
        [Test]
        public void Retry_Groups_AreIndependent()
        {
            var input = new AndroidControllerRetry(1f, 30f);
            var display = new AndroidControllerRetry(1f, 30f);
            input.Fail(0f);
            input.Fail(1f);
            Assert.That(input.IsReady(1.5f), Is.False);
            Assert.That(display.IsReady(1.5f), Is.True, "a failing group never gates another one");
        }

        /// <summary>
        /// Checks that a failed delivery retains the encoded artwork, that the dashboard is cleared first, and that the
        /// retained bytes are delivered once a later attempt succeeds.
        /// </summary>
        [Test]
        public void Artwork_FailedDelivery_RetainedAndDeliveredLater()
        {
            var bridge = new FakeArtworkBridge { Fail = true };
            var queue = new DashboardArtworkQueue();
            var cover = new byte[] { 1, 2, 3 };
            var graph = new byte[] { 4, 5 };
            queue.Reset();
            queue.Queue(DashboardArtworkQueue.Cover, cover);
            queue.Queue(DashboardArtworkQueue.Graph, graph);
            Assert.Throws<InvalidOperationException>(() => queue.Deliver(bridge, FakeArtworkBridge.Send));
            Assert.That(queue.HasWork, Is.True, "the encoded PNGs are retained after the failure");

            bridge.Fail = false;
            Assert.That(queue.Deliver(bridge, FakeArtworkBridge.Send), Is.True);
            Assert.That(bridge.Artwork.Count, Is.EqualTo(4));
            Assert.That(bridge.Artwork[0].Png, Is.Empty, "the dashboard is cleared first");
            Assert.That(bridge.Artwork[1].Png, Is.Empty);
            Assert.That(bridge.Artwork[2].Kind, Is.EqualTo(DashboardArtworkQueue.Cover));
            Assert.That(bridge.Artwork[2].Png, Is.SameAs(cover));
            Assert.That(bridge.Artwork[3].Kind, Is.EqualTo(DashboardArtworkQueue.Graph));
            Assert.That(bridge.Artwork[3].Png, Is.SameAs(graph));
            Assert.That(queue.HasWork, Is.False);
            Assert.That(queue.Deliver(bridge, FakeArtworkBridge.Send), Is.True);
            Assert.That(bridge.Artwork.Count, Is.EqualTo(4), "nothing is sent twice");
        }

        /// <summary>Checks that an untaken slot stays queued while a taken one is dropped, and that a reset drops both.</summary>
        [Test]
        public void Artwork_ReceiverMissing_KeepsUntakenSlot()
        {
            var bridge = new FakeArtworkBridge();
            var queue = new DashboardArtworkQueue();
            var cover = new byte[] { 1 };
            var graph = new byte[] { 2 };
            queue.Queue(DashboardArtworkQueue.Cover, cover);
            queue.Queue(DashboardArtworkQueue.Graph, graph);
            var delivered = queue.Deliver(bridge, (b, kind, png) => kind == DashboardArtworkQueue.Cover && FakeArtworkBridge.Send(b, kind, png));
            Assert.That(delivered, Is.False);
            Assert.That(queue.Pending(DashboardArtworkQueue.Cover), Is.Null, "the taken cover is dropped");
            Assert.That(queue.Pending(DashboardArtworkQueue.Graph), Is.SameAs(graph), "the untaken graph is retained");
            var newer = new byte[] { 3 };
            queue.Queue(DashboardArtworkQueue.Graph, newer);
            Assert.That(queue.Pending(DashboardArtworkQueue.Graph), Is.SameAs(newer), "the latest image replaces the slot");
            queue.Reset();
            Assert.That(queue.Pending(DashboardArtworkQueue.Graph), Is.Null);
            Assert.That(queue.HasWork, Is.True, "a reset clears the dashboard artwork");
            Assert.Throws<ArgumentOutOfRangeException>(() => queue.Queue(2, newer));
        }

        /// <summary>
        /// Checks cold boot with an external 1080x1920 surface, unplug, the buffer still reports
        /// 1080x1920 when the 0.5 s settle window ends, and the phone's 1080x2400 buffer arrives later. The stale
        /// external buffer never becomes the phone baseline.
        /// </summary>
        [Test]
        public void DisplayOwnership_ColdBootExternalThenUnplug_SettlesOnPhoneBuffer()
        {
            var display = new FakeDisplayBuffer(1080, 1920);
            var scaler = new MajAndroidDisplayScaler(display);
            var host = new FakeDisplayHost(display, scaler);
            var ownership = new ExternalDisplayOwnership(host);
            scaler.SetExternalOverride(true);
            scaler.Configure(80);

            // External session at launch: two matching 9:16 samples are reported, no resize is needed.
            var now = 0f;
            for (; now < 1f; now += .1f)
            {
                ownership.Update(now, 7, BindEpoch);
            }
            Assert.That(ownership.ExternalActive, Is.True);
            Assert.That(host.Reports, Is.EqualTo(new[] { (7L, 1080, 1920) }));

            // Unplug: the phone owns the output, but the buffer still reports the external size.
            var settled = false;
            var unplug = now;
            for (; now < unplug + 1.5f; now += .1f)
            {
                settled |= ownership.Update(now, 0, DetachEpoch);
            }
            Assert.That(settled, Is.False, "the stale 1080x1920 buffer must not settle the phone");
            Assert.That(ownership.PhoneSettled, Is.False);
            Assert.That(host.OverrideActive, Is.True, "phone scaling stays suspended");
            Assert.That(display.Requests, Is.EqualTo(0), "the scaler captured nothing");

            // The phone buffer arrives later.
            display.SetBuffer(1080, 2400);
            for (var end = now + 1f; now < end && !settled; now += .1f)
            {
                settled = ownership.Update(now, 0, DetachEpoch);
            }
            Assert.That(settled, Is.True);
            Assert.That(ownership.PhoneWidth, Is.EqualTo(1080));
            Assert.That(ownership.PhoneHeight, Is.EqualTo(2400));
            Assert.That(host.OverrideActive, Is.False);
            Assert.That(host.Resolutions, Is.Empty, "no resize was needed for a buffer that arrived on its own");

            scaler.Tick();
            Assert.That(display.RenderingWidth, Is.EqualTo(864), "80% of the phone, not of 1080x1920");
            Assert.That(display.RenderingHeight, Is.EqualTo(1920));
            scaler.Configure(100);
            Assert.That(display.RenderingWidth, Is.EqualTo(PhoneWidth), "the baseline is the phone buffer");
            Assert.That(display.RenderingHeight, Is.EqualTo(PhoneHeight));
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Disabled));
        }

        /// <summary>Checks that a phone buffer stuck at the external size gets the phone's real size requested once.</summary>
        [Test]
        public void DisplayOwnership_StuckExternalBuffer_RequestsPhoneSizeOnce()
        {
            var display = new FakeDisplayBuffer(1080, 1920);
            var scaler = new MajAndroidDisplayScaler(display);
            var host = new FakeDisplayHost(display, scaler) { FollowResolution = true };
            var ownership = new ExternalDisplayOwnership(host);
            var now = 0f;
            for (; now < 1f; now += .1f)
            {
                ownership.Update(now, 3, BindEpoch);
            }
            var settled = false;
            for (var end = now + ExternalDisplayOwnership.StaleBufferTimeout + 3f; now < end && !settled; now += .1f)
            {
                settled = ownership.Update(now, 0, DetachEpoch);
            }
            Assert.That(host.Resolutions, Is.EqualTo(new[] { (1080, 2400) }), "the phone's real size is requested once");
            Assert.That(settled, Is.True);
            Assert.That(ownership.PhoneHeight, Is.EqualTo(2400));
        }

        /// <summary>Checks that a 9:16 phone is never mistaken for a stale external buffer, and that two samples are required.</summary>
        [Test]
        public void DisplayOwnership_PhoneWithCabinetShape_SettlesAfterTwoSamples()
        {
            var display = new FakeDisplayBuffer(1080, 1920);
            var scaler = new MajAndroidDisplayScaler(display);
            var host = new FakeDisplayHost(display, scaler) { PhoneDisplayWidth = 1080, PhoneDisplayHeight = 1920 };
            var ownership = new ExternalDisplayOwnership(host);
            for (var now = 0f; now < 1f; now += .1f)
            {
                ownership.Update(now, 5, BindEpoch);
            }
            Assert.That(ownership.Update(1f, 0, DetachEpoch), Is.False, "the first phone poll starts the settle window");
            Assert.That(ownership.Update(1.5f, 0, DetachEpoch), Is.False, "the first sample is only a candidate");
            Assert.That(ownership.Update(1.6f, 0, DetachEpoch), Is.True, "the matching second sample settles");
            Assert.That(host.Resolutions, Is.Empty);
        }

        /// <summary>
        /// Checks the monitor is unplugged 200 ms after the first external poll, before any external
        /// size was sampled, and the rendering buffer keeps reporting 1080x1920 on a 1080x2400 phone. The stale buffer is
        /// rejected against the phone display's size, the phone size is requested once, and phone scaling is released
        /// only after two 1080x2400 rendering-buffer samples.
        /// </summary>
        [Test]
        public void DisplayOwnership_ShortExternalSession_RejectsStaleRenderingBuffer()
        {
            var display = new FakeDisplayBuffer(1080, 1920);
            var scaler = new MajAndroidDisplayScaler(display);
            var host = new FakeDisplayHost(display, scaler);
            var ownership = new ExternalDisplayOwnership(host);
            scaler.SetExternalOverride(true);

            // A 200 ms external session: no external size is ever sampled or reported.
            ownership.Update(0f, 9, BindEpoch);
            ownership.Update(.1f, 9, BindEpoch);
            ownership.Update(.2f, 9, BindEpoch);
            Assert.That(host.Reports, Is.Empty, "the session ended before its size was sampled");

            // Unplug: two stale 1080x1920 samples must not settle the phone.
            Assert.That(ownership.Update(.3f, 0, DetachEpoch), Is.False, "the first phone poll starts the settle window");
            Assert.That(ownership.Update(.85f, 0, DetachEpoch), Is.False, "the first stale sample is only a candidate");
            Assert.That(ownership.Update(.95f, 0, DetachEpoch), Is.False, "the second stale 1080x1920 sample is rejected");
            Assert.That(host.PhoneSizeQueries, Is.EqualTo(1), "the phone display size is queried");
            Assert.That(ownership.PhoneSettled, Is.False);
            Assert.That(host.OverrideActive, Is.True, "phone scaling stays suspended");
            Assert.That(display.Requests, Is.Zero, "the scaler captured nothing");

            // Still stale after the timeout: the phone's real size is requested once.
            var now = 1f;
            for (; now < .95f + ExternalDisplayOwnership.StaleBufferTimeout + 1.5f; now += .1f)
            {
                Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False, "a stale buffer never settles");
            }
            Assert.That(host.Resolutions, Is.EqualTo(new[] { (1080, 2400) }), "the phone size is requested exactly once");
            Assert.That(host.OverrideActive, Is.True);

            // The phone buffer arrives: two matching samples release phone scaling.
            display.SetBuffer(1080, 2400);
            Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False, "the first phone sample is only a candidate");
            Assert.That(ownership.Update(now + .1f, 0, DetachEpoch), Is.True, "the second matching sample settles");
            Assert.That(ownership.PhoneWidth, Is.EqualTo(1080));
            Assert.That(ownership.PhoneHeight, Is.EqualTo(2400));
            Assert.That(host.OverrideActive, Is.False);

            scaler.Configure(80);
            scaler.Configure(100);
            Assert.That(display.RenderingWidth, Is.EqualTo(PhoneWidth), "restoring 100% uses the phone buffer, not 1080x1920");
            Assert.That(display.RenderingHeight, Is.EqualTo(PhoneHeight));
        }

        /// <summary>
        /// Checks <c>Screen</c> already reports 1080x2400 while the rendering buffer the scaler
        /// captures still is 1080x1920. Phone scaling stays suspended until the rendering buffer itself reports
        /// 1080x2400 in two matching samples.
        /// </summary>
        [Test]
        public void DisplayOwnership_ScreenAheadOfRenderingBuffer_WaitsForRenderingBuffer()
        {
            var display = new FakeDisplayBuffer(1080, 1920);
            var scaler = new MajAndroidDisplayScaler(display);
            var host = new FakeDisplayHost(display, scaler);
            var ownership = new ExternalDisplayOwnership(host);
            scaler.SetExternalOverride(true);
            var now = 0f;
            for (; now < 1f; now += .1f)
            {
                ownership.Update(now, 7, BindEpoch);
            }
            Assert.That(host.Reports, Is.EqualTo(new[] { (7L, 1080, 1920) }));

            // Unplug: the screen follows the phone at once, the rendering buffer does not.
            display.SetScreen(1080, 2400);
            for (var end = now + 1.5f; now < end; now += .1f)
            {
                Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False, "a 1080x2400 screen does not settle a 1080x1920 rendering buffer");
            }
            Assert.That(ownership.PhoneSettled, Is.False);
            Assert.That(host.OverrideActive, Is.True, "phone scaling stays suspended");
            Assert.That(display.Requests, Is.Zero, "the scaler captured nothing");

            // The rendering buffer catches up: two matching samples are required.
            display.SetBuffer(1080, 2400);
            Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False, "the first rendering sample is only a candidate");
            Assert.That(host.OverrideActive, Is.True);
            Assert.That(ownership.Update(now + .1f, 0, DetachEpoch), Is.True, "the second matching rendering sample settles");
            Assert.That(host.OverrideActive, Is.False);

            scaler.Configure(80);
            scaler.Configure(100);
            Assert.That(display.RenderingWidth, Is.EqualTo(PhoneWidth), "the baseline is the phone rendering buffer");
            Assert.That(display.RenderingHeight, Is.EqualTo(PhoneHeight));
        }

        /// <summary>
        /// Checks a missed external session during bridge backoff: the first display poll fails and the bridge backs off for 1 s. Meanwhile
        /// an external route opens and closes, so the next poll sees session 0 with route epoch 2 while the rendering
        /// buffer is stuck at 1080x1920 on a 1080x2400 phone. The route epoch makes the poll query the phone display,
        /// reject the stale buffer and keep phone scaling suspended until the 1080x2400 buffer arrives.
        /// </summary>
        [Test]
        public void DisplayOwnership_SessionMissedDuringBridgeBackoff_RejectsStaleRenderingBuffer()
        {
            var display = new FakeDisplayBuffer(1080, 1920);
            var scaler = new MajAndroidDisplayScaler(display);
            var host = new FakeDisplayHost(display, scaler);
            var ownership = new ExternalDisplayOwnership(host);
            scaler.SetExternalOverride(true);
            scaler.Configure(80);

            // The first poll after the 1 s backoff: the whole external session fell between the polls.
            var now = 1f;
            Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False, "the first phone poll starts the settle window");
            Assert.That(ownership.Update(now + .5f, 0, DetachEpoch), Is.False, "the first stale sample is only a candidate");
            Assert.That(ownership.Update(now + .6f, 0, DetachEpoch), Is.False, "the second stale 1080x1920 sample is rejected");
            Assert.That(host.PhoneSizeQueries, Is.EqualTo(1), "the missed session makes the poll query the phone display size");
            Assert.That(ownership.ExternalActive, Is.False);
            Assert.That(ownership.PhoneSettled, Is.False);
            Assert.That(host.OverrideActive, Is.True, "phone scaling stays suspended");
            Assert.That(display.Requests, Is.Zero, "the scaler captured nothing");

            // Still stale after the timeout: the phone's real size is requested once.
            now += .7f;
            for (var end = now + ExternalDisplayOwnership.StaleBufferTimeout + 1f; now < end; now += .1f)
            {
                Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False, "a stale buffer never settles");
            }
            Assert.That(host.Resolutions, Is.EqualTo(new[] { (1080, 2400) }), "the phone size is requested exactly once");
            Assert.That(host.OverrideActive, Is.True);
            Assert.That(display.Requests, Is.Zero);

            // The phone buffer arrives: two matching rendering-buffer samples release phone scaling.
            display.SetBuffer(1080, 2400);
            Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False, "the first phone sample is only a candidate");
            Assert.That(host.OverrideActive, Is.True);
            Assert.That(ownership.Update(now + .1f, 0, DetachEpoch), Is.True, "the second matching sample settles");
            Assert.That(ownership.PhoneWidth, Is.EqualTo(1080));
            Assert.That(ownership.PhoneHeight, Is.EqualTo(2400));
            Assert.That(host.OverrideActive, Is.False);

            scaler.Tick();
            Assert.That(display.RenderingWidth, Is.EqualTo(864), "80% of the phone, not of 1080x1920");
            Assert.That(display.RenderingHeight, Is.EqualTo(1920));
            scaler.Configure(100);
            Assert.That(display.RenderingWidth, Is.EqualTo(PhoneWidth), "restoring 100% produces the phone buffer");
            Assert.That(display.RenderingHeight, Is.EqualTo(PhoneHeight));
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Disabled));
        }

        /// <summary>
        /// Checks a missed external session on a settled phone: the phone owns a 1080x2400 buffer, then an external
        /// session opens and closes between two polls and leaves 1080x1920 behind. The new route epoch suspends phone
        /// scaling again, the stale buffer is rejected, and the scaler's baseline is the 1080x2400 phone buffer.
        /// </summary>
        [Test]
        public void DisplayOwnership_SessionMissedAfterPhoneSettled_RevalidatesPhoneBuffer()
        {
            var display = new FakeDisplayBuffer(PhoneWidth, PhoneHeight);
            var scaler = new MajAndroidDisplayScaler(display);
            var host = new FakeDisplayHost(display, scaler);
            var ownership = new ExternalDisplayOwnership(host);
            scaler.SetExternalOverride(true);

            // The phone settles without any route change.
            Assert.That(ownership.Update(0f, 0, ExternalDisplayOwnership.NoRouteEpoch), Is.False);
            Assert.That(ownership.Update(.5f, 0, ExternalDisplayOwnership.NoRouteEpoch), Is.False);
            Assert.That(ownership.Update(.6f, 0, ExternalDisplayOwnership.NoRouteEpoch), Is.True, "the phone buffer settles");
            Assert.That(host.OverrideActive, Is.False);
            Assert.That(host.PhoneSizeQueries, Is.Zero, "no route change, no validation");

            // A whole external session between two polls leaves its size in the buffer; the route epoch goes 0 -> 2.
            display.SetBuffer(1080, 1920);
            var now = 2f;
            Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False);
            Assert.That(ownership.PhoneSettled, Is.False, "the missed session revokes the settled phone buffer");
            Assert.That(host.OverrideActive, Is.True, "phone scaling is suspended again");
            scaler.Configure(80);
            Assert.That(display.Requests, Is.Zero, "a reduction configured meanwhile captures no baseline");

            for (var end = now + ExternalDisplayOwnership.StaleBufferTimeout + 1.5f; now < end; now += .1f)
            {
                Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False, "the stale 1080x1920 buffer never settles");
            }
            Assert.That(host.PhoneSizeQueries, Is.EqualTo(1), "the phone display size is queried");
            Assert.That(host.Resolutions, Is.EqualTo(new[] { (1080, 2400) }), "the phone size is requested exactly once");
            Assert.That(host.OverrideActive, Is.True);
            Assert.That(display.Requests, Is.Zero);

            display.SetBuffer(1080, 2400);
            Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False, "the first phone sample is only a candidate");
            Assert.That(ownership.Update(now + .1f, 0, DetachEpoch), Is.True, "the second matching sample settles");
            Assert.That(host.OverrideActive, Is.False);

            // The same epoch, or a replaced display owner's NoRouteEpoch, is no new route change.
            Assert.That(ownership.Update(now + 1f, 0, DetachEpoch), Is.False);
            Assert.That(ownership.Update(now + 1.1f, 0, ExternalDisplayOwnership.NoRouteEpoch), Is.False);
            Assert.That(ownership.PhoneSettled, Is.True);
            Assert.That(host.OverrideActive, Is.False);

            scaler.Tick();
            Assert.That(display.RenderingWidth, Is.EqualTo(864), "80% of the phone, not of 1080x1920");
            Assert.That(display.RenderingHeight, Is.EqualTo(1920));
            scaler.Configure(100);
            Assert.That(display.RenderingWidth, Is.EqualTo(PhoneWidth), "restoring 100% produces the phone buffer");
            Assert.That(display.RenderingHeight, Is.EqualTo(PhoneHeight));
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Disabled));
        }

        /// <summary>
        /// Checks a reduction selected before the recovery poll: on a settled 1080x2400 phone an external session opens and closes between
        /// two polls and leaves 1080x1920 behind. Before the recovery poll runs, 80% is selected while phone scaling is
        /// still released, so the scaler captures the stale 1080x1920 buffer; its write does not land yet. The recovery
        /// poll validates two 1080x2400 rendering samples and hands them to the scaler as its 100% restore target.
        /// </summary>
        [Test]
        public void DisplayOwnership_ReductionSelectedBeforeRecoveryPoll_RestoresValidatedPhoneBuffer()
        {
            var display = new FakeDisplayBuffer(PhoneWidth, PhoneHeight);
            var scaler = new MajAndroidDisplayScaler(display);
            var host = new FakeDisplayHost(display, scaler);
            var ownership = new ExternalDisplayOwnership(host);
            scaler.SetExternalOverride(true);
            Assert.That(ownership.Update(0f, 0, ExternalDisplayOwnership.NoRouteEpoch), Is.False);
            Assert.That(ownership.Update(.5f, 0, ExternalDisplayOwnership.NoRouteEpoch), Is.False);
            Assert.That(ownership.Update(.6f, 0, ExternalDisplayOwnership.NoRouteEpoch), Is.True, "the phone settles at 100%");
            Assert.That(host.OverrideActive, Is.False);

            // A missed external session leaves 1080x1920 behind (route epoch 0 -> 2), and 80% is selected before the
            // recovery poll: phone scaling is still released, so the stale buffer becomes the scaler's baseline.
            display.SetBuffer(1080, 1920);
            display.HoldWrites = true;
            scaler.Configure(80);
            Assert.That(display.Requests, Is.EqualTo(1), "the 80% request was issued before the recovery poll");
            Assert.That(display.RenderingHeight, Is.EqualTo(1920), "and has not landed yet");

            // The recovery poll suspends phone scaling and rejects the stale buffer.
            var now = 2f;
            Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False);
            Assert.That(host.OverrideActive, Is.True, "the missed session suspends phone scaling again");
            for (var end = now + ExternalDisplayOwnership.StaleBufferTimeout + 1.5f; now < end; now += .1f)
            {
                Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False, "the stale 1080x1920 buffer never settles");
            }
            Assert.That(host.PhoneSizeQueries, Is.EqualTo(1));
            Assert.That(host.Resolutions, Is.EqualTo(new[] { (1080, 2400) }), "the phone size is requested exactly once");

            // Two 1080x2400 rendering samples release phone scaling with the validated phone buffer.
            display.SetBuffer(1080, 2400);
            display.HoldWrites = false;
            Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False, "the first phone sample is only a candidate");
            Assert.That(ownership.Update(now + .1f, 0, DetachEpoch), Is.True, "the second matching sample settles");
            Assert.That(host.OverrideActive, Is.False);

            scaler.Tick();
            Assert.That(display.RenderingWidth, Is.EqualTo(864), "80% of 1080x2400, not of 1080x1920");
            Assert.That(display.RenderingHeight, Is.EqualTo(1920));
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Active));
            scaler.Configure(100);
            Assert.That(display.RenderingWidth, Is.EqualTo(PhoneWidth), "restoring 100% produces the validated phone buffer");
            Assert.That(display.RenderingHeight, Is.EqualTo(PhoneHeight), "not the stale 1080x1920 baseline");
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Disabled));
        }

        /// <summary>
        /// Checks a reduction selected before the recovery poll when the 80% write selected before the recovery poll lands at once:
        /// the recovery poll validates the scaler's own 864x1920 reduction, which has the phone's shape. That reduction is
        /// never adopted as the 100% restore target, and neither is the stale 1080x1920 baseline.
        /// </summary>
        [Test]
        public void DisplayOwnership_ReductionLandedBeforeRecoveryPoll_RestoresPhoneSize()
        {
            var display = new FakeDisplayBuffer(PhoneWidth, PhoneHeight);
            var scaler = new MajAndroidDisplayScaler(display);
            var host = new FakeDisplayHost(display, scaler);
            var ownership = new ExternalDisplayOwnership(host);
            scaler.SetExternalOverride(true);
            Assert.That(ownership.Update(0f, 0, ExternalDisplayOwnership.NoRouteEpoch), Is.False);
            Assert.That(ownership.Update(.5f, 0, ExternalDisplayOwnership.NoRouteEpoch), Is.False);
            Assert.That(ownership.Update(.6f, 0, ExternalDisplayOwnership.NoRouteEpoch), Is.True, "the phone settles at 100%");

            display.SetBuffer(1080, 1920);
            scaler.Configure(80);
            Assert.That(display.RenderingWidth, Is.EqualTo(864), "the 80% write lands before the recovery poll");
            Assert.That(display.RenderingHeight, Is.EqualTo(1920));

            var now = 2f;
            var settled = ownership.Update(now, 0, DetachEpoch);
            Assert.That(host.OverrideActive, Is.True, "the missed session suspends phone scaling again");
            for (var end = now + 1f; now < end && !settled; now += .1f)
            {
                settled = ownership.Update(now, 0, DetachEpoch);
            }
            Assert.That(settled, Is.True, "the reduced buffer has the phone's shape and settles");
            Assert.That(host.OverrideActive, Is.False);

            scaler.Tick();
            Assert.That(display.RenderingWidth, Is.EqualTo(864));
            Assert.That(display.RenderingHeight, Is.EqualTo(1920));
            scaler.Configure(100);
            Assert.That(display.RenderingWidth, Is.EqualTo(PhoneWidth), "restoring 100% produces the phone size");
            Assert.That(display.RenderingHeight, Is.EqualTo(PhoneHeight), "not the reduction or the stale 1080x1920 baseline");
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Disabled));
        }

        /// <summary>A Unity display substitute backed by a <see cref="FakeDisplayBuffer"/> and a real scaler.</summary>
        private sealed class FakeDisplayHost : IExternalDisplayHost
        {
            /// <summary>The substitute display buffer.</summary>
            private readonly FakeDisplayBuffer _display;
            /// <summary>The scaler whose external override this host controls.</summary>
            private readonly MajAndroidDisplayScaler _scaler;

            /// <summary>Creates the host.</summary>
            /// <param name="display">The substitute display buffer.</param>
            /// <param name="scaler">The scaler whose external override this host controls.</param>
            public FakeDisplayHost(FakeDisplayBuffer display, MajAndroidDisplayScaler scaler)
            {
                _display = display;
                _scaler = scaler;
            }

            /// <summary>Gets or sets whether a resolution request resizes the buffer immediately.</summary>
            public bool FollowResolution { get; set; }
            /// <summary>Gets or sets the phone display's real width.</summary>
            public int PhoneDisplayWidth { get; set; } = PhoneWidth;
            /// <summary>Gets or sets the phone display's real height.</summary>
            public int PhoneDisplayHeight { get; set; } = PhoneHeight;
            /// <summary>Gets whether phone scaling is suspended.</summary>
            public bool OverrideActive { get; private set; } = true;
            /// <summary>Gets the requested resolutions.</summary>
            public List<(int, int)> Resolutions { get; } = new();
            /// <summary>Gets the reported external render sizes.</summary>
            public List<(long, int, int)> Reports { get; } = new();
            /// <inheritdoc/>
            public int ScreenWidth => _display.ScreenWidth;
            /// <inheritdoc/>
            public int ScreenHeight => _display.ScreenHeight;
            /// <inheritdoc/>
            public int RenderingWidth => _display.RenderingWidth;
            /// <inheritdoc/>
            public int RenderingHeight => _display.RenderingHeight;

            /// <inheritdoc/>
            public void SetResolution(int width, int height)
            {
                Resolutions.Add((width, height));
                if (FollowResolution)
                {
                    _display.SetBuffer(width, height);
                }
            }

            /// <inheritdoc/>
            public void SetExternalOverride(bool active, int validatedPhoneWidth = 0, int validatedPhoneHeight = 0)
            {
                OverrideActive = active;
                _scaler.SetExternalOverride(active, validatedPhoneWidth, validatedPhoneHeight);
            }

            /// <summary>Gets the number of phone display size queries.</summary>
            public int PhoneSizeQueries { get; private set; }

            /// <inheritdoc/>
            public bool TryGetPhoneDisplaySize(out int width, out int height)
            {
                PhoneSizeQueries++;
                width = PhoneDisplayWidth;
                height = PhoneDisplayHeight;
                return true;
            }

            /// <inheritdoc/>
            public void ReportRenderSize(long session, int width, int height)
            {
                Reports.Add((session, width, height));
            }

            /// <inheritdoc/>
            public void Log(string message)
            {
            }
        }

        /// <summary>A display substitute whose rendering buffer follows each request immediately.</summary>
        private sealed class FakeDisplayBuffer : IMajDisplayBuffer
        {
            /// <summary>Creates a portrait display with the given native size.</summary>
            /// <param name="width">The native and initial rendering width.</param>
            /// <param name="height">The native and initial rendering height.</param>
            public FakeDisplayBuffer(int width, int height)
            {
                SystemWidth = PhoneWidth;
                SystemHeight = PhoneHeight;
                SetBuffer(width, height);
            }

            /// <summary>Gets the number of rendering-size requests.</summary>
            public int Requests { get; private set; }
            /// <summary>Gets or sets whether rendering-size requests are counted but leave the buffer unchanged.</summary>
            public bool HoldWrites { get; set; }
            /// <inheritdoc/>
            public bool IsAvailable => true;
            /// <inheritdoc/>
            public int ScreenWidth { get; private set; }
            /// <inheritdoc/>
            public int ScreenHeight { get; private set; }
            /// <inheritdoc/>
            public int RenderingWidth { get; private set; }
            /// <inheritdoc/>
            public int RenderingHeight { get; private set; }
            /// <inheritdoc/>
            public int SystemWidth { get; }
            /// <inheritdoc/>
            public int SystemHeight { get; }

            /// <summary>Simulates another owner resizing the buffer.</summary>
            /// <param name="width">The new buffer width.</param>
            /// <param name="height">The new buffer height.</param>
            public void SetBuffer(int width, int height)
            {
                ScreenWidth = RenderingWidth = width;
                ScreenHeight = RenderingHeight = height;
            }

            /// <summary>Simulates the screen size changing before the rendering buffer follows.</summary>
            /// <param name="width">The new screen width.</param>
            /// <param name="height">The new screen height.</param>
            public void SetScreen(int width, int height)
            {
                ScreenWidth = width;
                ScreenHeight = height;
            }

            /// <inheritdoc/>
            public void SetRenderingResolution(int width, int height, int percent)
            {
                Requests++;
                if (HoldWrites)
                {
                    return;
                }
                RenderingWidth = width;
                RenderingHeight = height;
            }
        }

        /// <summary>A statistics record substitute.</summary>
        private sealed class StatsRecord
        {
            /// <summary>Creates a record.</summary>
            /// <param name="miss">The miss count.</param>
            public StatsRecord(int miss)
            {
                Miss = miss;
            }

            /// <summary>Gets the miss count.</summary>
            public int Miss { get; }
        }

        /// <summary>An artwork receiver substitute that records deliveries and fails on request.</summary>
        private sealed class FakeArtworkBridge
        {
            /// <summary>Sends one artwork slot: throws while failing, otherwise records it and reports it as taken.</summary>
            public static readonly Func<FakeArtworkBridge, int, byte[], bool> Send = (bridge, kind, png) =>
            {
                if (bridge.Fail)
                {
                    throw new InvalidOperationException("artwork failed");
                }
                bridge.Artwork.Add((kind, png));
                return true;
            };

            /// <summary>Gets or sets whether deliveries throw.</summary>
            public bool Fail { get; set; }
            /// <summary>Gets the delivered artwork slots.</summary>
            public List<(int Kind, byte[] Png)> Artwork { get; } = new();
        }
    }
}
