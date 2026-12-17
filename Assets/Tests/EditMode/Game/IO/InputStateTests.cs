using System;
using MajdataPlay.IO;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>Verifies the per-frame UI input state machines <see cref="InputControlState"/> and <see cref="InputRepeatState"/>.</summary>
    public class InputStateTests
    {
        /// <summary>Test-local publisher independent of the live input manager.</summary>
        private readonly UiInputFrame.Buffer _buffer = new();

        /// <summary>Simulated cabinet buttons.</summary>
        private readonly InputControlState[] _buttons = new InputControlState[UiInputSource.ButtonCount];

        /// <summary>Simulated touch sensors.</summary>
        private readonly InputControlState[] _sensors = new InputControlState[UiInputSource.SensorCount];

        /// <summary>Publishes the simulated controls and optional physical masks.</summary>
        /// <param name="frame">The timeline frame.</param>
        /// <param name="generation">The scene reset generation.</param>
        /// <param name="previous">Previous raw statuses.</param>
        /// <param name="current">Current raw statuses.</param>
        /// <returns>The current test frame.</returns>
        private UiInputFrame Publish(ulong frame, uint generation, ulong previous = 0, ulong current = 0)
        {
            return _buffer.Publish(frame, generation, _buttons, _sensors, previous, current);
        }

        /// <summary>A 100 ms step, half of the expected menu confirmation delay.</summary>
        private const float StepSeconds = 0.1f;

        /// <summary>Checks that a press is reported in its frame and the click completes after 200 ms of unscaled time.</summary>
        [Test]
        public void ControlState_Press_CompletesClickAfterTwoHundredMilliseconds()
        {
            var state = default(InputControlState);

            state.Update(true, true, false, 0.01f);
            Assert.That(state.IsPressed, Is.True);
            Assert.That(state.PressedThisFrame, Is.True);
            Assert.That(state.ReleasedThisFrame, Is.False);
            Assert.That(state.ClickCompletedThisFrame, Is.False);

            state.Update(true, false, false, StepSeconds);
            Assert.That(state.PressedThisFrame, Is.False);
            Assert.That(state.ClickCompletedThisFrame, Is.False);

            state.Update(true, false, false, StepSeconds);
            Assert.That(state.ClickCompletedThisFrame, Is.False, "completion is published on the next frame");

            state.Update(true, false, false, 0.01f);
            Assert.That(state.ClickCompletedThisFrame, Is.True);

            state.Update(true, false, false, 0.01f);
            Assert.That(state.ClickCompletedThisFrame, Is.False, "completion lasts a single frame");
        }

        /// <summary>Checks that a release completes after 100 ms and reports how long the control was held.</summary>
        [Test]
        public void ControlState_Release_ReportsHeldDuration()
        {
            var state = default(InputControlState);
            state.Update(true, true, false, 0.25f);
            state.Update(true, false, false, 0.5f);

            state.Update(false, false, true, 0.01f);
            Assert.That(state.IsPressed, Is.False);
            Assert.That(state.ReleasedThisFrame, Is.True);
            Assert.That(state.ReleaseCompletedThisFrame, Is.False);

            state.Update(false, false, false, StepSeconds);
            Assert.That(state.ReleaseCompletedThisFrame, Is.False);
            Assert.That(state.ReleaseHeldDuration, Is.EqualTo(0f));

            state.Update(false, false, false, 0.01f);
            Assert.That(state.ReleaseCompletedThisFrame, Is.True);
            Assert.That(state.ReleaseHeldDuration, Is.EqualTo(0.75f).Within(1e-5f));

            state.Update(false, false, false, 0.01f);
            Assert.That(state.ReleaseCompletedThisFrame, Is.False);
            Assert.That(state.ReleaseHeldDuration, Is.EqualTo(0f));
        }

        /// <summary>Checks that a second press while a click is pending does not restart the click.</summary>
        [Test]
        public void ControlState_RepeatedPressWhilePending_KeepsTheFirstClick()
        {
            var state = default(InputControlState);
            state.Update(true, true, false, 0f);
            state.Update(false, false, true, StepSeconds);
            state.Update(true, true, false, StepSeconds);
            Assert.That(state.ClickCompletedThisFrame, Is.False);

            state.Update(true, false, false, 0f);

            Assert.That(state.ClickCompletedThisFrame, Is.True);
        }

        /// <summary>Checks that negative frame times do not advance the timers.</summary>
        [Test]
        public void ControlState_NegativeDeltaTime_IsIgnored()
        {
            var state = default(InputControlState);
            state.Update(true, true, false, 0f);

            for (var i = 0; i < 5; i++)
            {
                state.Update(true, false, false, -1f);
                Assert.That(state.ClickCompletedThisFrame, Is.False);
            }
        }

        /// <summary>Checks that a scene change suppresses a held control until it is released.</summary>
        [Test]
        public void ControlState_SceneChangeWhileHeld_SuppressesUntilRelease()
        {
            var state = default(InputControlState);
            state.Update(true, true, false, 0.1f);

            state.ResetForSceneChange(true);
            Assert.That(state.IsPressed, Is.False);

            state.Update(true, false, false, 1f);
            Assert.That(state.IsPressed, Is.False, "held input stays suppressed");

            state.Update(false, false, true, 0.1f);
            Assert.That(state.ReleasedThisFrame, Is.False, "the release ending suppression is swallowed");

            state.Update(true, true, false, 0.1f);
            Assert.That(state.PressedThisFrame, Is.True);
        }

        /// <summary>Checks that a scene change while released clears the state without suppression.</summary>
        [Test]
        public void ControlState_SceneChangeWhileReleased_ClearsPendingCompletions()
        {
            var state = default(InputControlState);
            state.Update(true, true, false, 0f);

            state.ResetForSceneChange(false);
            state.Update(false, false, false, 1f);
            state.Update(false, false, false, 1f);

            Assert.That(state.ClickCompletedThisFrame, Is.False);
            Assert.That(state.IsPressed, Is.False);
        }

        /// <summary>Checks that the first press fires immediately and repeats after the delay and interval.</summary>
        [Test]
        public void RepeatState_HoldingFiresImmediatelyThenRepeats()
        {
            var state = default(InputRepeatState);

            Assert.That(state.Update(true, false, 0.016f, 0.5f, 0.1f, out var direction), Is.True);
            Assert.That(direction, Is.EqualTo(1));
            Assert.That(state.Update(true, false, 0.5f, 0.5f, 0.1f, out _), Is.False, "the delay has not passed the first interval");
            Assert.That(state.Update(true, false, 0.11f, 0.5f, 0.1f, out _), Is.True, "first repeat after delay + interval");
            Assert.That(state.Update(true, false, 0.05f, 0.5f, 0.1f, out _), Is.False);
            Assert.That(state.Update(true, false, 0.06f, 0.5f, 0.1f, out _), Is.True, "second repeat after another interval");
        }

        /// <summary>Checks that a distinct first repeat interval is honoured before the regular interval.</summary>
        [Test]
        public void RepeatState_FirstRepeatIntervalDiffersFromLaterIntervals()
        {
            var state = default(InputRepeatState);
            state.Update(false, true, 0f, 0.2f, 0.3f, 0.05f, out var direction);
            Assert.That(direction, Is.EqualTo(-1));

            Assert.That(state.Update(false, true, 0.45f, 0.2f, 0.3f, 0.05f, out _), Is.False);
            Assert.That(state.Update(false, true, 0.06f, 0.2f, 0.3f, 0.05f, out _), Is.True);
            Assert.That(state.Update(false, true, 0.05f, 0.2f, 0.3f, 0.05f, out _), Is.True);
        }

        /// <summary>Checks that releasing both directions resets the state and reports no direction.</summary>
        [Test]
        public void RepeatState_Release_ResetsAndFiresAgainOnNextPress()
        {
            var state = default(InputRepeatState);
            state.Update(true, false, 0f, 0.5f, 0.1f, out _);

            Assert.That(state.Update(false, false, 0.1f, 0.5f, 0.1f, out var direction), Is.False);
            Assert.That(direction, Is.EqualTo(0));
            Assert.That(state.Update(true, false, 0.1f, 0.5f, 0.1f, out _), Is.True);
        }

        /// <summary>Checks that the positive direction wins when both directions are pressed.</summary>
        [Test]
        public void RepeatState_BothPressed_PrefersPositive()
        {
            var state = default(InputRepeatState);

            state.Update(true, true, 0f, 0.5f, 0.1f, out var direction);

            Assert.That(direction, Is.EqualTo(1));
        }

        /// <summary>Checks that switching direction while held does not fire until the new direction repeats.</summary>
        [Test]
        public void RepeatState_SwitchingDirection_DoesNotFireImmediately()
        {
            var state = default(InputRepeatState);
            state.Update(true, false, 0f, 0.5f, 0.1f, out _);

            Assert.That(state.Update(false, true, 0.01f, 0.5f, 0.1f, out var direction), Is.False);
            Assert.That(direction, Is.EqualTo(-1));
            Assert.That(state.Update(false, true, 0.7f, 0.5f, 0.1f, out _), Is.True, "the held time keeps accumulating");
        }

        /// <summary>Checks that suppression swallows input until both directions are released.</summary>
        [Test]
        public void RepeatState_SuppressUntilRelease_SwallowsHeldInput()
        {
            var state = default(InputRepeatState);
            state.SuppressUntilRelease();

            Assert.That(state.Update(true, false, 1f, 0.1f, 0.1f, out _), Is.False);
            Assert.That(state.Update(true, false, 1f, 0.1f, 0.1f, out _), Is.False);
            Assert.That(state.Update(false, false, 0f, 0.1f, 0.1f, out _), Is.False);
            Assert.That(state.Update(true, false, 0f, 0.1f, 0.1f, out _), Is.True);
        }

        /// <summary>Checks that zero or negative intervals and frame times are clamped to a minimum.</summary>
        [Test]
        public void RepeatState_NonPositiveIntervals_UseTheMinimum()
        {
            var state = default(InputRepeatState);
            state.Update(true, false, 0f, 0f, 0f, out _);

            Assert.That(state.Update(true, false, -1f, 0f, 0f, out _), Is.False, "negative time does not advance");
            Assert.That(state.Update(true, false, 0.0015f, 0f, 0f, out _), Is.True);
            Assert.That(state.Update(true, false, 0.0015f, 0f, 0f, out _), Is.True);
        }

        /// <summary>Checks that a non-finite frame time does not advance the delayed click timer.</summary>
        [Test]
        public void ControlState_NonFiniteDeltaTime_IsIgnored()
        {
            var state = default(InputControlState);
            state.Update(true, true, false, 0f);

            state.Update(true, false, false, float.NaN);
            state.Update(true, false, false, float.PositiveInfinity);
            state.Update(true, false, false, float.NegativeInfinity);
            state.Update(true, false, false, StepSeconds);
            Assert.That(state.ClickCompletedThisFrame, Is.False, "only positive finite time advances the delay");
            state.Update(true, false, false, StepSeconds);
            Assert.That(state.ClickCompletedThisFrame, Is.False, "the pulse is published on the following frame");

            state.Update(true, false, false, 0.01f);
            Assert.That(state.ClickCompletedThisFrame, Is.True);
        }

        /// <summary>Checks that the hold helper shares one timer across thresholds and ignores invalid deltas.</summary>
        [Test]
        public void HoldState_ThresholdsShareTimerAndRejectInvalidDelta()
        {
            var hold = default(UiHoldState);
            hold.Advance(true, 0.5f);

            Assert.That(hold.HeldDuration, Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(hold.IsAtLeast(0.5f), Is.True);
            Assert.That(hold.IsGreaterThan(0.5f), Is.False);
            Assert.That(hold.GetProgress(1f), Is.EqualTo(0.5f).Within(1e-5f));

            hold.Advance(true, float.NaN);
            hold.Advance(true, float.PositiveInfinity);
            hold.Advance(true, -1f);
            Assert.That(hold.HeldDuration, Is.EqualTo(0.5f).Within(1e-5f));

            hold.Advance(true, 0.1f);
            Assert.That(hold.IsGreaterThan(0.5f), Is.True);
            hold.Cancel();
            Assert.That(hold.IsHeld, Is.False);
            Assert.That(hold.HeldDuration, Is.EqualTo(0f));
        }

        /// <summary>Checks that a single source binding reports control signals and caches one published frame.</summary>
        [Test]
        public void ActionBinding_SingleSource_ReportsSignalsAndCachesFrame()
        {
            var binding = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.A1);
            SetSensorState(SensorArea.A1, true, true, false);
            var frame = Publish(1, 1);
            var first = binding.Sample(frame);
            Assert.That(first.IsPressed, Is.True);
            Assert.That(first.PressedThisFrame, Is.True);
            Assert.That(first.ReleasedThisFrame, Is.False);

            SetSensorState(SensorArea.A1, true, false, false, clickCompleted: true);
            var cached = binding.Sample(frame);
            Assert.That(cached.ClickCompletedThisFrame, Is.False, "the same published frame is sampled once");
            Assert.That(cached.PressedThisFrame, Is.True);

            var next = binding.Sample(Publish(2, 1));
            Assert.That(next.PressedThisFrame, Is.False);
            Assert.That(next.ClickCompletedThisFrame, Is.True);
        }

        /// <summary>Checks that a multi-source immediate action presses once and releases only after every source releases.</summary>
        [Test]
        public void ActionBinding_LatchedAny_OverlapAndRelayDoNotRetrigger()
        {
            var binding = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.LatchedAny, SensorArea.A1, SensorArea.A2);
            SetSensorState(SensorArea.A1, true, true, false);
            Assert.That(binding.Sample(Publish(1, 1)).PressedThisFrame, Is.True);

            SetSensorState(SensorArea.A1, false, false, true);
            SetSensorState(SensorArea.A2, true, true, false);
            var relay = binding.Sample(Publish(2, 1));
            Assert.That(relay.IsPressed, Is.True);
            Assert.That(relay.PressedThisFrame, Is.False, "the relay keeps the action held");
            Assert.That(relay.ReleasedThisFrame, Is.False);

            SetSensorState(SensorArea.A2, false, false, true);
            var released = binding.Sample(Publish(3, 1));
            Assert.That(released.ReleasedThisFrame, Is.True);

            SetSensorState(SensorArea.A1, true, true, false);
            Assert.That(binding.Sample(Publish(4, 1)).PressedThisFrame, Is.True);
        }

        /// <summary>Checks that the explicit compatibility aggregation keeps independent source pulses in one frame.</summary>
        [Test]
        public void ActionBinding_PerSource_KeepsLegacyPulsesAndMergesSameFrame()
        {
            var binding = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.A1, SensorArea.A2);
            SetSensorState(SensorArea.A1, true, true, false);
            Assert.That(binding.Sample(Publish(1, 1)).PressedThisFrame, Is.True);

            SetSensorState(SensorArea.A1, false, false, true);
            SetSensorState(SensorArea.A2, true, true, false);
            var relay = binding.Sample(Publish(2, 1));
            Assert.That(relay.PressedThisFrame, Is.True);
            Assert.That(relay.ReleasedThisFrame, Is.True);

            SetSensorState(SensorArea.A2, false, false, true);
            Assert.That(binding.Sample(Publish(3, 1)).ReleasedThisFrame, Is.True);
        }

        /// <summary>Checks that delayed release completions carry the duration of the released source.</summary>
        [Test]
        public void ActionBinding_ReleaseCompleted_CarriesHeldDuration()
        {
            var binding = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A2);
            SetButtonState(ButtonZone.A2, true, true, false);
            binding.Sample(Publish(1, 1));
            SetButtonState(ButtonZone.A2, false, false, true);
            binding.Sample(Publish(2, 1));
            SetButtonState(ButtonZone.A2, false, false, false, releaseCompleted: true, releaseDuration: 0.75f);

            var snapshot = binding.Sample(Publish(3, 1));

            Assert.That(snapshot.ReleaseCompletedThisFrame, Is.True);
            Assert.That(snapshot.ReleaseHeldDuration, Is.EqualTo(0.75f).Within(1e-5f));
            Assert.That(snapshot.ReleaseCompletedMask, Is.EqualTo(1UL));
        }

        /// <summary>Checks that a cancelled hold must release and press again before it acts.</summary>
        [Test]
        public void ActionBinding_Cancel_HoldsStaySuppressedUntilPhysicalRelease()
        {
            var binding = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A2);
            SetButtonState(ButtonZone.A2, true, true, false, pressVersion: 1);
            Assert.That(binding.Sample(Publish(1, 1)).PressedThisFrame, Is.True);

            binding.Cancel(Publish(1, 1));
            var staleHeld = binding.Sample(Publish(2, 1));
            Assert.That(staleHeld.IsPressed, Is.False);
            Assert.That(staleHeld.PressedThisFrame, Is.False);

            SetButtonState(ButtonZone.A2, false, false, true, pressVersion: 1);
            var staleRelease = binding.Sample(Publish(3, 1));
            Assert.That(staleRelease.ReleasedThisFrame, Is.False, "the old hold's release is not a new action");
            Assert.That(staleRelease.IsPressed, Is.False);

            SetButtonState(ButtonZone.A2, true, true, false, pressVersion: 2);
            Assert.That(binding.Sample(Publish(4, 1)).PressedThisFrame, Is.True, "a new press after release works");
        }

        /// <summary>Checks suppression even before the binding has cached its first raw sample.</summary>
        [Test]
        public void ActionBinding_CancelBeforeSampling_SwallowsRawHoldAndRelease()
        {
            var binding = new UiActionBinding(UiActionSampling.RawState, UiActionAggregation.PerSource, SensorArea.B2);
            var bit = UiInputSource.From(SensorArea.B2).Bit;
            var frame = Publish(1, 1, 0, bit);
            binding.Cancel(frame);
            Assert.That(binding.Sample(frame).IsPressed, Is.False);
            Assert.That(binding.Sample(Publish(2, 1, bit, 0)).ReleasedThisFrame, Is.False);
            Assert.That(binding.Sample(Publish(3, 1, 0, bit)).PressedThisFrame, Is.True);
        }

        /// <summary>Checks a new physical press when the old release occurred while the action was disabled.</summary>
        [Test]
        public void ActionBinding_RawCancel_RecognizesNextPressAfterSkippedRelease()
        {
            var binding = new UiActionBinding(UiActionSampling.RawState, UiActionAggregation.PerSource, SensorArea.B2);
            var bit = UiInputSource.From(SensorArea.B2).Bit;
            SetSensorState(SensorArea.B2, true, true, false, pressVersion: 1);
            var frame = Publish(1, 1, 0, bit);
            binding.Cancel(frame);
            Assert.That(binding.Sample(frame).PressedThisFrame, Is.False);
            SetSensorState(SensorArea.B2, true, true, false, pressVersion: 2);
            Assert.That(binding.Sample(Publish(3, 1, 0, bit)).PressedThisFrame, Is.True);
        }

        /// <summary>Checks a snapshot is isolated from live state and expires even on a repeated frame number.</summary>
        [Test]
        public void Frame_RepublishingInvalidatesOldViewsAndBindingCaches()
        {
            var binding = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A2);
            SetButtonState(ButtonZone.A2, true, true, false);
            var first = Publish(10, 1, 0, UiInputSource.From(ButtonZone.A2).Bit);
            SetButtonState(ButtonZone.A2, false, false, true);
            Assert.That(first.HasActivity, Is.True);
            Assert.That(first.GetState(ButtonZone.A2).IsPressed, Is.True);
            Assert.That(binding.Sample(first).PressedThisFrame, Is.True);
            var second = Publish(10, 1);
            Assert.That(first.IsValid, Is.False);
            Assert.That(first.GetState(ButtonZone.A2).ReleasedThisFrame, Is.False);
            Assert.That(binding.Sample(first).PressedThisFrame, Is.False);
            Assert.That(binding.Sample(second).ReleasedThisFrame, Is.True);
            _buffer.Invalidate();
            Assert.That(second.IsValid, Is.False);
            Assert.That(binding.Sample(second).ReleasedThisFrame, Is.False);
        }

        /// <summary>Checks a scene reset discards pending clicks and the previous aggregate latch.</summary>
        [Test]
        public void Frame_NewGenerationStartsWithFreshActions()
        {
            var binding = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.LatchedAny, ButtonZone.A2);
            SetButtonState(ButtonZone.A2, true, true, false);
            var first = Publish(10, 1);
            Assert.That(binding.Sample(first).PressedThisFrame, Is.True);
            binding.Cancel(first);
            Assert.That(binding.Sample(Publish(10, 2)).PressedThisFrame, Is.True);
        }

        /// <summary>Exercises real control timers and binding windows across two rapid taps.</summary>
        /// <param name="cancel">Whether focus changed between the first and second taps.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void ActionBinding_RapidTaps_ConfirmOnceForTheFirstAcceptedPress(bool cancel)
        {
            var binding = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A4);
            var completions = 0;
            var releases = 0;
            for (var i = 0; i < 15; i++)
            {
                var pressed = i == 0 || i == 2;
                var released = i == 1 || i == 3;
                _buttons[(int)ButtonZone.A4].Update(pressed, pressed, released, 0.0625f);
                var frame = Publish((ulong)i, 1);
                var result = binding.Sample(frame);
                Assert.That(binding.Sample(frame).ClickCompletedThisFrame, Is.EqualTo(result.ClickCompletedThisFrame));
                if (result.ClickCompletedThisFrame)
                {
                    completions++;
                    Assert.That(i, Is.EqualTo(cancel ? 7 : 5));
                }
                if (result.ReleaseCompletedThisFrame)
                {
                    releases++;
                    Assert.That(i, Is.EqualTo(6), "only the second tap can finish a release");
                }
                if (cancel && i == 1)
                {
                    binding.Cancel(frame);
                }
            }
            Assert.That(completions, Is.EqualTo(1));
            Assert.That(releases, Is.EqualTo(1));
        }

        /// <summary>Checks that cancellation does not swallow the first genuine press that follows it.</summary>
        [Test]
        public void ActionBinding_Cancel_AllowsTheFirstNewPress()
        {
            var binding = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A2);
            binding.Sample(Publish(1, 1));
            binding.Cancel(Publish(1, 1));

            SetButtonState(ButtonZone.A2, true, true, false, pressVersion: 2);
            var snapshot = binding.Sample(Publish(2, 1));

            Assert.That(snapshot.PressedThisFrame, Is.True);
            Assert.That(snapshot.IsPressed, Is.True);
        }

        /// <summary>Checks that delayed pulses owned by a cancelled press cannot pass through a new press.</summary>
        [Test]
        public void ActionBinding_Cancel_DropsOldPendingPulsesAfterNewPress()
        {
            var binding = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A2);
            SetButtonState(ButtonZone.A2, true, true, false, pressVersion: 1);
            binding.Sample(Publish(1, 1));
            binding.Cancel(Publish(1, 1));

            SetButtonState(
                ButtonZone.A2,
                isPressed: true,
                pressedThisFrame: true,
                releasedThisFrame: false,
                clickCompleted: true,
                releaseCompleted: true,
                pressVersion: 2,
                clickOwnerVersion: 1,
                releaseOwnerVersion: 1);
            var newPress = binding.Sample(Publish(2, 1));
            Assert.That(newPress.PressedThisFrame, Is.True);
            Assert.That(newPress.ClickCompletedThisFrame, Is.False, "the old click pulse still belongs to press one");
            Assert.That(newPress.ReleaseCompletedThisFrame, Is.False, "the old release pulse still belongs to press one");

            SetButtonState(
                ButtonZone.A2,
                isPressed: true,
                pressedThisFrame: false,
                releasedThisFrame: false,
                clickCompleted: true,
                pressVersion: 2,
                clickOwnerVersion: 2);
            Assert.That(binding.Sample(Publish(3, 1)).ClickCompletedThisFrame, Is.True, "the new press's pulse is accepted");
        }

        /// <summary>Checks that a navigation token is stable before and after the input frame is published in one update.</summary>
        [Test]
        public void FrameClock_BeforeAndAfterPublish_UsesTheSameFrameToken()
        {
            var originalFrame = PrivateMember.GetStaticField<ulong>(typeof(MajTimeline), "_frameCount");
            try
            {
                PrivateMember.SetStaticField(typeof(MajTimeline), "_frameCount", originalFrame);
                UiInputFrameClock.OnSceneReset();
                var upcoming = originalFrame + 1;
                Assert.That(UiInputFrameClock.GetNavigationFrame(), Is.EqualTo(upcoming));

                var gate = default(UiNavigationGate);
                Assert.That(gate.TryClaim(), Is.True);
                PrivateMember.SetStaticField(typeof(MajTimeline), "_frameCount", upcoming);
                UiInputFrameClock.OnSamplingStarted();
                Assert.That(gate.TryClaim(), Is.False, "a synchronous input callback belongs to the same frame");
                UiInputFrameClock.OnInputFramePublished(Publish(upcoming, InputManager.UiInputGeneration));
                Assert.That(gate.TryClaim(), Is.False, "publication cannot grant a second navigation");
                Assert.That(UiInputFrameClock.GetNavigationFrame(), Is.EqualTo(upcoming));

                UiInputFrameClock.OnLateUpdate();
                Assert.That(UiInputFrameClock.GetNavigationFrame(), Is.EqualTo(upcoming + 1));
            }
            finally
            {
                PrivateMember.SetStaticField(typeof(MajTimeline), "_frameCount", originalFrame);
                UiInputFrameClock.OnSceneReset();
            }
        }

        /// <summary>Checks that a pending release from the previous press cannot be delivered after a new press.</summary>
        [Test]
        public void ActionBinding_NewPress_RejectsPreviousPressDelayedPulse()
        {
            var binding = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A2);
            SetButtonState(ButtonZone.A2, true, true, false, pressVersion: 1);
            binding.Sample(Publish(1, 1));
            SetButtonState(ButtonZone.A2, false, false, true, pressVersion: 1);
            binding.Sample(Publish(2, 1));

            SetButtonState(
                ButtonZone.A2,
                isPressed: true,
                pressedThisFrame: true,
                releasedThisFrame: false,
                releaseCompleted: true,
                pressVersion: 2,
                releaseOwnerVersion: 1);
            var newPress = binding.Sample(Publish(3, 1));
            Assert.That(newPress.PressedThisFrame, Is.True);
            Assert.That(newPress.ReleaseCompletedThisFrame, Is.False, "the pending release belongs to press one");

            SetButtonState(
                ButtonZone.A2,
                isPressed: true,
                pressedThisFrame: false,
                releasedThisFrame: false,
                clickCompleted: true,
                pressVersion: 2,
                clickOwnerVersion: 2);
            Assert.That(binding.Sample(Publish(4, 1)).ClickCompletedThisFrame, Is.True);
        }

        /// <summary>Checks the login command mailbox merges one frame, requires the stage, and clears on consume.</summary>
        [Test]
        public void CommandMailbox_MergesSameFrameAndRejectsStaleStage()
        {
            var mailbox = default(UiCommandMailbox);
            var frame = Publish(7, 3);
            mailbox.Enqueue(frame, 4, UiLoginCommandFlags.RefreshQrCode);
            mailbox.Enqueue(frame, 4, UiLoginCommandFlags.Cancel);
            Assert.That(mailbox.Consume(frame, 4), Is.EqualTo(UiLoginCommandFlags.RefreshQrCode | UiLoginCommandFlags.Cancel));
            Assert.That(mailbox.Consume(frame, 4), Is.EqualTo(UiLoginCommandFlags.None));

            mailbox.Enqueue(frame, 5, UiLoginCommandFlags.Submit);
            Assert.That(mailbox.Consume(frame, 6), Is.EqualTo(UiLoginCommandFlags.None), "another authorization stage cannot replay it");
            mailbox.Enqueue(frame, 5, UiLoginCommandFlags.Submit);
            mailbox.Expire(Publish(8, 3));
            Assert.That(mailbox.Consume(frame, 5), Is.EqualTo(UiLoginCommandFlags.None), "an expired frame is cleared");
        }

        /// <summary>Writes one simulated sensor control state.</summary>
        /// <param name="area">The sensor.</param>
        /// <param name="isPressed">Whether it is held.</param>
        /// <param name="pressedThisFrame">Whether it was pressed this frame.</param>
        /// <param name="releasedThisFrame">Whether it was released this frame.</param>
        /// <param name="clickCompleted">Whether a delayed click completed this frame.</param>
        /// <param name="releaseCompleted">Whether a delayed release completed this frame.</param>
        /// <param name="releaseDuration">The held duration carried by a release completion.</param>
        /// <param name="pressVersion">The simulated press version, or zero to infer one for non-idle states.</param>
        /// <param name="clickOwnerVersion">The press version that owns the completed click.</param>
        /// <param name="releaseOwnerVersion">The press version that owns the completed release.</param>
        private void SetSensorState(
            SensorArea area,
            bool isPressed,
            bool pressedThisFrame,
            bool releasedThisFrame,
            bool clickCompleted = false,
            bool releaseCompleted = false,
            float releaseDuration = 0f,
            uint pressVersion = 0,
            uint clickOwnerVersion = 0,
            uint releaseOwnerVersion = 0)
        {
            var states = _sensors;
            object state = new InputControlState();
            SetControlState(state, isPressed, pressedThisFrame, releasedThisFrame, clickCompleted, releaseCompleted, releaseDuration, pressVersion, clickOwnerVersion, releaseOwnerVersion);
            states[(int)area] = (InputControlState)state;
        }

        /// <summary>Writes one simulated button control state.</summary>
        /// <param name="zone">The button.</param>
        /// <param name="isPressed">Whether it is held.</param>
        /// <param name="pressedThisFrame">Whether it was pressed this frame.</param>
        /// <param name="releasedThisFrame">Whether it was released this frame.</param>
        /// <param name="clickCompleted">Whether a delayed click completed this frame.</param>
        /// <param name="releaseCompleted">Whether a delayed release completed this frame.</param>
        /// <param name="releaseDuration">The held duration carried by a release completion.</param>
        /// <param name="pressVersion">The simulated press version, or zero to infer one for non-idle states.</param>
        /// <param name="clickOwnerVersion">The press version that owns the completed click.</param>
        /// <param name="releaseOwnerVersion">The press version that owns the completed release.</param>
        private void SetButtonState(
            ButtonZone zone,
            bool isPressed,
            bool pressedThisFrame,
            bool releasedThisFrame,
            bool clickCompleted = false,
            bool releaseCompleted = false,
            float releaseDuration = 0f,
            uint pressVersion = 0,
            uint clickOwnerVersion = 0,
            uint releaseOwnerVersion = 0)
        {
            var states = _buttons;
            object state = new InputControlState();
            SetControlState(state, isPressed, pressedThisFrame, releasedThisFrame, clickCompleted, releaseCompleted, releaseDuration, pressVersion, clickOwnerVersion, releaseOwnerVersion);
            states[(int)zone] = (InputControlState)state;
        }

        /// <summary>Fills the public read-only properties of a boxed control state.</summary>
        /// <param name="state">The boxed control state.</param>
        /// <param name="isPressed">Whether it is held.</param>
        /// <param name="pressedThisFrame">Whether it was pressed this frame.</param>
        /// <param name="releasedThisFrame">Whether it was released this frame.</param>
        /// <param name="clickCompleted">Whether a delayed click completed this frame.</param>
        /// <param name="releaseCompleted">Whether a delayed release completed this frame.</param>
        /// <param name="releaseDuration">The held duration carried by a release completion.</param>
        /// <param name="pressVersion">The simulated press version, or zero to infer one for non-idle states.</param>
        /// <param name="clickOwnerVersion">The press version that owns the completed click.</param>
        /// <param name="releaseOwnerVersion">The press version that owns the completed release.</param>
        private static void SetControlState(
            object state,
            bool isPressed,
            bool pressedThisFrame,
            bool releasedThisFrame,
            bool clickCompleted,
            bool releaseCompleted,
            float releaseDuration,
            uint pressVersion,
            uint clickOwnerVersion,
            uint releaseOwnerVersion)
        {
            var inferredVersion = isPressed || pressedThisFrame || releasedThisFrame || clickCompleted || releaseCompleted ? 1u : 0u;
            var version = pressVersion != 0u ? pressVersion : inferredVersion;
            PrivateMember.SetProperty(state, nameof(InputControlState.IsPressed), isPressed);
            PrivateMember.SetProperty(state, nameof(InputControlState.PressedThisFrame), pressedThisFrame);
            PrivateMember.SetProperty(state, nameof(InputControlState.ReleasedThisFrame), releasedThisFrame);
            PrivateMember.SetProperty(state, nameof(InputControlState.ClickCompletedThisFrame), clickCompleted);
            PrivateMember.SetProperty(state, nameof(InputControlState.ReleaseCompletedThisFrame), releaseCompleted);
            PrivateMember.SetProperty(state, nameof(InputControlState.ReleaseHeldDuration), releaseDuration);
            PrivateMember.SetProperty(state, nameof(InputControlState.PressVersion), version);
            PrivateMember.SetProperty(state, nameof(InputControlState.ClickCompletedPressVersion), clickCompleted ? (clickOwnerVersion != 0u ? clickOwnerVersion : version) : 0u);
            PrivateMember.SetProperty(state, nameof(InputControlState.ReleaseCompletedPressVersion), releaseCompleted ? (releaseOwnerVersion != 0u ? releaseOwnerVersion : version) : 0u);
        }

        /// <summary>Resets the test controls before every test case.</summary>
        [SetUp]
        public void ClearControlStates()
        {
            Array.Clear(_buttons, 0, _buttons.Length);
            Array.Clear(_sensors, 0, _sensors.Length);
            _buffer.Invalidate();
        }
    }
}
