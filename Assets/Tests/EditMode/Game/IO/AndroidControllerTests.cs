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

        /// <summary>Builds a Java input frame from its held and edge words.</summary>
        /// <param name="heldButtons">The buttons held now.</param>
        /// <param name="heldTouch">The physical touch held now.</param>
        /// <param name="buttonEdges">The button rising edges.</param>
        /// <param name="touchEdges">The touch rising edges.</param>
        /// <param name="status">The status flags.</param>
        /// <returns>A frame of <see cref="AndroidControllerFrame.FrameLength"/> values.</returns>
        private static long[] JavaFrame(long heldButtons, long heldTouch, long buttonEdges, long touchEdges, long status = 3)
        {
            return new[]
            {
                heldButtons | buttonEdges, heldTouch | touchEdges, buttonEdges, touchEdges, status, heldButtons, heldTouch
            };
        }

        /// <summary>Checks that every physical touch bit gives its exact held state and a single click per press.</summary>
        [Test]
        public void InputState_TouchBits_HeldStateAndSingleClick()
        {
            for (var i = 0; i < AndroidControllerFrame.RawTouchCount; i++)
            {
                var state = new AndroidControllerInputState();
                Assert.That(state.ApplyFrame(JavaFrame(0, 1L << i, 0, 1L << i)), Is.True);
                Assert.That(state.TouchStates[i], Is.True);
                Assert.That(state.TouchHadOn[i], Is.True);
                Assert.That(state.TouchClicks[i], Is.EqualTo(1));
                Assert.That(state.TouchStates[(i + 1) % AndroidControllerFrame.RawTouchCount], Is.False);

                state.ApplyFrame(JavaFrame(0, 1L << i, 0, 0));
                Assert.That(state.TouchStates[i], Is.True, "still held");
                Assert.That(state.TouchHadOff[i], Is.False, "no release while held");
                Assert.That(state.TouchClicks[i], Is.Zero, "a held touch never repeats a tap");
            }
        }

        /// <summary>
        /// Checks that a press released before the frame was read is reported as observed on and off and as a click, but
        /// never as held, so the game does not keep a released sensor or button pressed for a frame.
        /// </summary>
        [Test]
        public void InputState_PressReleasedBetweenFrames_IsClickNotHeld()
        {
            var state = new AndroidControllerInputState();
            state.ApplyFrame(JavaFrame(0, 0, 1L << 2, 1L << 5));
            Assert.That(state.TouchStates[5], Is.False);
            Assert.That(state.TouchHadOn[5], Is.True);
            Assert.That(state.TouchHadOff[5], Is.True);
            Assert.That(state.TouchClicks[5], Is.EqualTo(1));
            Assert.That(state.ButtonStates[2], Is.False);
            Assert.That(state.ButtonHadOn[2], Is.True);
            Assert.That(state.ButtonHadOff[2], Is.True);
            Assert.That(state.ButtonClicks[2], Is.EqualTo(1));
        }

        /// <summary>Checks that every ring button keeps its held state and that the P1 switch lands on button index 9.</summary>
        [Test]
        public void InputState_Buttons_RingAndP1()
        {
            for (var i = 0; i < AndroidControllerFrame.ButtonClickCount; i++)
            {
                var state = new AndroidControllerInputState();
                state.ApplyFrame(JavaFrame(1L << i, 0, 1L << i, 0));
                Assert.That(state.ButtonStates[i], Is.True);
                Assert.That(state.ButtonClicks[i], Is.EqualTo(1));
            }
            var p1 = new AndroidControllerInputState();
            p1.ApplyFrame(JavaFrame(1L << AndroidControllerFrame.P1Bit, 0, 1L << AndroidControllerFrame.P1Bit, 0));
            Assert.That(p1.ButtonStates[AndroidControllerFrame.P1ButtonIndex], Is.True);
            Assert.That(p1.ButtonStates[3], Is.False, "P1 never doubles as A4");
            Assert.That(p1.ButtonClicks.ToArray(), Is.All.Zero, "P1 has no ring click slot");
        }

        /// <summary>Checks that a malformed frame is rejected, and that the unused 35th touch slot always stays released.</summary>
        [Test]
        public void InputState_MalformedFrameRejectedAndUnusedSlotReleased()
        {
            var state = new AndroidControllerInputState();
            Assert.That(state.ApplyFrame(null), Is.False);
            Assert.That(state.ApplyFrame(new long[5]), Is.False, "the old five-value frame has no exact held state");
            state.ApplyFrame(JavaFrame(0, -1L, 0, -1L));
            Assert.That(state.TouchStates[AndroidControllerFrame.TransportSlotCount - 1], Is.False);
            Assert.That(state.TouchHadOff[AndroidControllerFrame.TransportSlotCount - 1], Is.True);
        }

        /// <summary>
        /// Checks the HID report path: a tap between two frames is one click with no held state, and sliding from C1 to
        /// C2 while C stays held is not a second click of logical C.
        /// </summary>
        [Test]
        public void InputState_Reports_TapBetweenFramesAndCenterSlide()
        {
            var state = new AndroidControllerInputState();
            var touch = new bool[AndroidControllerFrame.RawTouchCount];
            var buttons = new bool[AndroidControllerFrame.ButtonStateCount];
            state.BeginObservations();
            touch[4] = true;
            state.Observe(touch, buttons);
            touch[4] = false;
            state.Observe(touch, buttons);
            state.EndObservations();
            Assert.That(state.TouchStates[4], Is.False);
            Assert.That(state.TouchHadOn[4], Is.True);
            Assert.That(state.TouchClicks[4], Is.EqualTo(1));

            state.BeginObservations();
            touch[AndroidControllerFrame.RawC1Index] = true;
            state.Observe(touch, buttons);
            touch[AndroidControllerFrame.RawC2Index] = true;
            state.Observe(touch, buttons);
            touch[AndroidControllerFrame.RawC1Index] = false;
            state.Observe(touch, buttons);
            state.EndObservations();
            Assert.That(AndroidControllerFrame.LogicalSensorClicks(state.TouchClicks, AndroidControllerFrame.RawC1Index),
                Is.EqualTo(1), "C1 to C2 while C is held is one click");
            Assert.That(state.TouchClicks[AndroidControllerFrame.RawC2Index], Is.Zero);

            state.BeginObservations();
            state.EndObservations();
            Assert.That(state.TouchStates[AndroidControllerFrame.RawC2Index], Is.True, "no report keeps the held state");
            Assert.That(state.TouchHadOff[AndroidControllerFrame.RawC2Index], Is.False);
        }

        /// <summary>
        /// Checks the release after a controller's final reports: a tap and a held press of the frame keep their clicks and
        /// observed-on flags while nothing stays held, as when the controller is unplugged right after them.
        /// </summary>
        [Test]
        public void InputState_ReleaseHeld_KeepsTheFramesPresses()
        {
            var state = new AndroidControllerInputState();
            var touch = new bool[AndroidControllerFrame.RawTouchCount];
            var buttons = new bool[AndroidControllerFrame.ButtonStateCount];
            state.BeginObservations();
            buttons[0] = true;
            state.Observe(touch, buttons);
            buttons[0] = false;
            buttons[1] = true;
            touch[5] = true;
            state.Observe(touch, buttons);
            state.EndObservations();
            state.ReleaseHeld();
            Assert.That(state.ButtonClicks[0], Is.EqualTo(1), "a tap of the final reports still counts");
            Assert.That(state.ButtonClicks[1], Is.EqualTo(1), "so does a press held at the end");
            Assert.That(state.TouchClicks[5], Is.EqualTo(1));
            Assert.That(state.ButtonHadOn[1] && state.ButtonHadOff[1] && state.TouchHadOn[5] && state.TouchHadOff[5],
                Is.True, "a released control was on and is off during the frame");
            Assert.That(state.ButtonStates[1] || state.TouchStates[5], Is.False, "nothing stays held");
        }

        /// <summary>
        /// Checks which presses follow a release the controller saw: a press seen first after a reset is none, a press
        /// after an observed or confirmed release is one, and the flag lasts for its frame only.
        /// </summary>
        [Test]
        public void InputState_PressedAfterRelease_NeedsASeenRelease()
        {
            var state = new AndroidControllerInputState();
            var touch = new bool[AndroidControllerFrame.RawTouchCount];
            var buttons = new bool[AndroidControllerFrame.ButtonStateCount];
            state.BeginObservations();
            buttons[0] = true;
            buttons[1] = true;
            state.Observe(touch, buttons);
            state.EndObservations();
            Assert.That(state.ButtonClicks[0], Is.EqualTo(1));
            Assert.That(state.ButtonPressedAfterRelease[0] || state.ButtonPressedAfterRelease[1], Is.False,
                "presses seen first follow no seen release");

            state.BeginObservations();
            buttons[0] = false;
            state.Observe(touch, buttons);
            buttons[0] = true;
            state.Observe(touch, buttons);
            state.EndObservations();
            Assert.That(state.ButtonPressedAfterRelease[0], Is.True, "a press after an observed release");
            Assert.That(state.ButtonPressedAfterRelease[1], Is.False, "B, held since it was first seen, is none");

            state.BeginObservations();
            state.EndObservations();
            Assert.That(state.ButtonPressedAfterRelease[0], Is.False, "the flag lasts for its frame only");

            state.Release();
            state.ConfirmButtonsReleased();
            state.BeginObservations();
            Array.Clear(buttons, 0, buttons.Length);
            buttons[1] = true;
            state.Observe(touch, buttons);
            state.EndObservations();
            Assert.That(state.ButtonPressedAfterRelease[1], Is.True, "a press after a confirmed neutral state");
        }

        /// <summary>
        /// Checks the clicks after a seen release, which a handover counts: a press held in the first report, then
        /// released and tapped once, is two clicks of which one follows the release; a tap after a neutral report is one
        /// of each; a press held throughout is a click but none after a release; Java's edges all follow a release.
        /// </summary>
        [Test]
        public void InputState_ClicksAfterRelease_SkipAPressSeenFirst()
        {
            var state = new AndroidControllerInputState();
            var touch = new bool[AndroidControllerFrame.RawTouchCount];
            var buttons = new bool[AndroidControllerFrame.ButtonStateCount];
            state.BeginObservations();
            foreach (var a1 in new[] { true, false, true, false })
            {
                buttons[0] = a1;
                state.Observe(touch, buttons);
            }
            state.EndObservations();
            Assert.That(state.ButtonClicks[0], Is.EqualTo(2), "every press is a click");
            Assert.That(state.ButtonClicksAfterRelease[0], Is.EqualTo(1), "only the tap after the release follows one");

            state.BeginObservations();
            buttons[0] = true;
            state.Observe(touch, buttons);
            buttons[0] = false;
            state.Observe(touch, buttons);
            state.EndObservations();
            Assert.That(state.ButtonClicks[0], Is.EqualTo(1));
            Assert.That(state.ButtonClicksAfterRelease[0], Is.EqualTo(1), "a tap after a seen release counts in both");

            state.Release();
            state.BeginObservations();
            buttons[1] = true;
            state.Observe(touch, buttons);
            state.EndObservations();
            Assert.That(state.ButtonClicks[1], Is.EqualTo(1));
            Assert.That(state.ButtonClicksAfterRelease[1], Is.Zero, "a press held throughout follows no release");

            state.BeginObservations();
            state.EndObservations();
            Assert.That(state.ButtonClicksAfterRelease[0], Is.Zero, "the count lasts for its frame only");

            var frame = new long[AndroidControllerFrame.FrameLength];
            frame[AndroidControllerFrame.ButtonEdgesIndex] = 1L << 2;
            Assert.That(state.ApplyFrame(frame), Is.True);
            Assert.That(state.ButtonClicks[2] == 1 && state.ButtonClicksAfterRelease[2] == 1, Is.True,
                "a Java edge follows a release Java saw");
        }

        /// <summary>
        /// Checks the Oniimai center fold between two Unity polls: Java latches C1 and C2 once each, so its center press
        /// count decides; C1, release, C2 is two clicks of C, sliding C1, C1+C2, C2 is one, and a frame without the
        /// count keeps the folded edges.
        /// </summary>
        /// <param name="touchEdges">The latched C1 and C2 edges.</param>
        /// <param name="centerClicks">The center press count Java reports in the status word.</param>
        /// <param name="expected">The expected clicks of the game's C sensor.</param>
        [TestCase(3L << AndroidControllerFrame.RawC1Index, 2L, 2)]
        [TestCase(1L << AndroidControllerFrame.RawC1Index, 1L, 1)]
        [TestCase(3L << AndroidControllerFrame.RawC1Index, 0L, 1)]
        public void InputState_OniimaiCenterClickCount(long touchEdges, long centerClicks, int expected)
        {
            var state = new AndroidControllerInputState();
            var status = 3 | (centerClicks << AndroidControllerFrame.CenterClicksShift);
            Assert.That(state.ApplyFrame(JavaFrame(0, 1L << AndroidControllerFrame.RawC2Index, 0, touchEdges, status)), Is.True);
            var center = AndroidControllerFrame.RawC1Index;
            Assert.That(AndroidControllerFrame.LogicalSensorClicks(state.TouchClicks, center), Is.EqualTo(expected));
            Assert.That(AndroidControllerFrame.LogicalSensorClicks(state.TouchClicks, center + 1), Is.Zero,
                "C2 never counts as the sensor after C");
            Assert.That(state.TouchStates[AndroidControllerFrame.RawC2Index], Is.True, "the held state is unchanged");
        }

        /// <summary>
        /// Checks the logical sensor projection: C folds C1 and C2 by maximum, the sensors after C2 shift down by one,
        /// and an index outside the 33 game sensors is rejected.
        /// </summary>
        [Test]
        public void LogicalSensorClicks_FoldsCenterAndShiftsLaterSensors()
        {
            var controller = new int[AndroidControllerFrame.RawTouchCount];
            controller[0] = 1;
            controller[1] = 2;
            controller[AndroidControllerFrame.RawC2Index] = 1;
            controller[33] = 1;
            Assert.That(AndroidControllerFrame.LogicalSensorClicks(controller, 0), Is.EqualTo(1));
            Assert.That(AndroidControllerFrame.LogicalSensorClicks(controller, 1), Is.EqualTo(2));
            Assert.That(AndroidControllerFrame.LogicalSensorClicks(controller, AndroidControllerFrame.RawC1Index),
                Is.EqualTo(1), "C2 folds into C");
            Assert.That(AndroidControllerFrame.LogicalSensorClicks(controller, 32), Is.EqualTo(1), "E8 shifts down by one");
            Assert.That(() => AndroidControllerFrame.LogicalSensorClicks(controller, 33),
                Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        /// <summary>
        /// Checks the click arbitration on the timestamped gameplay clicks: a zone keeps the larger of its pointer and
        /// controller counts, dated pointer clicks stay in order, controller clicks are added undated, the undated click
        /// the stock path derived from the controller's own press edge is replaced, and an idle controller leaves the
        /// pointer clicks unchanged.
        /// </summary>
        [Test]
        public void MergeClicks_TakeMaxOfPointerAndControllerCounts()
        {
            var seenByBoth = new List<long> { 1200 };
            AndroidControllerFrame.MergeClicks(1, false, seenByBoth);
            Assert.That(seenByBoth, Is.EqualTo(new[] { 1200L }), "a touch seen by phone and controller counts once");

            var controllerOnly = new List<long>();
            AndroidControllerFrame.MergeClicks(2, false, controllerOnly);
            Assert.That(controllerOnly, Is.EqualTo(new[] { 0L, 0L }), "controller clicks are undated");

            var pointerFirst = new List<long> { 900 };
            AndroidControllerFrame.MergeClicks(3, false, pointerFirst);
            Assert.That(pointerFirst, Is.EqualTo(new[] { 900L, 0L, 0L }), "dated clicks stay before undated clicks");

            var pointerOnly = new List<long> { 100, 200, 300 };
            AndroidControllerFrame.MergeClicks(0, false, pointerOnly);
            Assert.That(pointerOnly, Is.EqualTo(new[] { 100L, 200L, 300L }), "an idle controller keeps pointer clicks");

            var edge = new List<long> { 500, 0 };
            AndroidControllerFrame.MergeClicks(1, true, edge);
            Assert.That(edge, Is.EqualTo(new[] { 500L }), "the controller count replaces its own edge click");

            var edgeHeldOnly = new List<long> { 0 };
            AndroidControllerFrame.MergeClicks(0, true, edgeHeldOnly);
            Assert.That(edgeHeldOnly, Is.Empty, "a held state seeded without a counted edge is no click");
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
        /// Checks a return to the phone whose external and phone buffers have the same 9:16 shape while the phone holder
        /// becomes ready late: no sample, resize or scaler release happens while Java reports
        /// <see cref="ExternalDisplayOwnership.Returning"/>, and the phone settles after two samples once it reports zero.
        /// </summary>
        [Test]
        public void DisplayOwnership_ReturningWithEqualShapes_WaitsForPhoneSurface()
        {
            var display = new FakeDisplayBuffer(1080, 1920);
            var scaler = new MajAndroidDisplayScaler(display);
            var host = new FakeDisplayHost(display, scaler) { PhoneDisplayWidth = 1080, PhoneDisplayHeight = 1920 };
            var ownership = new ExternalDisplayOwnership(host);
            var now = 0f;
            for (; now < 1f; now += .1f)
            {
                ownership.Update(now, 5, BindEpoch);
            }
            Assert.That(ownership.ExternalActive, Is.True);
            Assert.That(host.Reports, Is.EqualTo(new[] { (5L, 1080, 1920) }));

            for (var end = now + ExternalDisplayOwnership.StaleBufferTimeout + 3f; now < end; now += .1f)
            {
                Assert.That(ownership.Update(now, ExternalDisplayOwnership.Returning, DetachEpoch), Is.False,
                    "nothing settles while the phone surface is not ready");
            }
            Assert.That(ownership.ExternalActive, Is.False);
            Assert.That(ownership.PhoneSettled, Is.False);
            Assert.That(host.OverrideActive, Is.True, "phone scaling stays suspended");
            Assert.That(host.Resolutions, Is.Empty, "no resize while returning");
            Assert.That(host.Reports, Has.Count.EqualTo(1), "no external size is reported while returning");
            Assert.That(display.Requests, Is.EqualTo(0), "the scaler captured nothing");

            Assert.That(ownership.Update(now, 0, DetachEpoch), Is.False, "the first phone poll starts the settle window");
            Assert.That(ownership.Update(now + .5f, 0, DetachEpoch), Is.False, "the first sample is only a candidate");
            Assert.That(ownership.Update(now + .6f, 0, DetachEpoch), Is.True, "the matching second sample settles");
            Assert.That(host.OverrideActive, Is.False);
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
