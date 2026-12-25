using System;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Setting;
using NUnit.Framework;
#if !GODOT
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
#endif

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>Checks input consumption and modal transitions without constructing a Unity scene.</summary>
    public class UiInputStackTests
    {
        /// <summary>Reusable publisher for isolated tests.</summary>
        private readonly UiInputFrame.Buffer _publisher = new();

        /// <summary>All simulated buttons.</summary>
        private readonly InputControlState[] _buttons = new InputControlState[UiInputSource.ButtonCount];

        /// <summary>All simulated sensors.</summary>
        private readonly InputControlState[] _sensors = new InputControlState[UiInputSource.SensorCount];

        /// <summary>Timeline counter independent of other fixtures.</summary>
        private ulong _frame;

        /// <summary>Previous held mask.</summary>
        private ulong _previous;

        /// <summary>Resets fixture state without modifying live device services.</summary>
        [SetUp]
        public void Reset()
        {
            Array.Clear(_buttons, 0, _buttons.Length);
            Array.Clear(_sensors, 0, _sensors.Length);
            _previous = 0;
            _frame = 0;
        }

        /// <summary>Generates one 50 ms input frame for the specified contacts.</summary>
        /// <param name="held">Contacts that remain down.</param>
        /// <returns>A new isolated dispatch.</returns>
        private UiInputContext Step(params UiInputSource[] held)
        {
            var mask = 0UL;
            foreach (var source in held)
            {
                mask |= source.Bit;
            }
            for (var i = 0; i < UiInputSource.SourceCount; i++)
            {
                var bit = 1UL << i;
                var current = (bit & mask) != 0;
                var previous = (bit & _previous) != 0;
                var states = i < _buttons.Length ? _buttons : _sensors;
                var index = i < _buttons.Length ? i : i - _buttons.Length;
                states[index].Update(current, current && !previous, !current && previous, 0.05f);
            }
            var frame = _publisher.Publish(++_frame, 77, _buttons, _sensors, _previous, mask);
            _previous = mask;
            return new UiInputContext(frame);
        }

        /// <summary>Checks that global contact identity is independent of local binding index or device type.</summary>
        [Test]
        public void Context_ClaimsPhysicalSourcesWithoutHidingVisualFeedback()
        {
            var first = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.A3);
            var second = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.D4, SensorArea.A3);
            var button = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A3);
            var context = Step(SensorArea.A3, ButtonZone.A3);
            Assert.That(context.TryConsume(first, UiTrigger.Pressed), Is.True);
            Assert.That(context.TryConsume(second, UiTrigger.Pressed), Is.False);
            Assert.That(context.Read(second).PressedThisFrame, Is.True);
            Assert.That(context.TryConsume(button, UiTrigger.Pressed), Is.True);
            Assert.That(context.TryConsume(button, UiTrigger.Pressed), Is.False);
        }

        /// <summary>Checks that a partial or blocked chord leaves its other sources available to the next handler.</summary>
        [Test]
        public void Context_ChordsRequireEveryContactAndConsumeAtomically()
        {
            var first = UiInputSource.From(ButtonZone.A2).Bit;
            var second = UiInputSource.From(ButtonZone.A3).Bit;
            var chord = first | second;
            var partial = Step(ButtonZone.A2, SensorArea.A3);
            Assert.That(partial.TryConsumeChord(0), Is.False);
            Assert.That(partial.TryConsumeChord(chord), Is.False);
            Assert.That(partial.Consumed, Is.Zero);

            var blocked = Step(ButtonZone.A2, ButtonZone.A3, SensorArea.A2);
            blocked.BlockSources(first);
            Assert.That(blocked.TryConsumeChord(chord), Is.False);
            Assert.That(blocked.Consumed, Is.EqualTo(first));
            Assert.That(blocked.TryConsumeChord(second), Is.True);
            Assert.That(blocked.TryConsumeChord(UiInputSource.From(SensorArea.A2).Bit), Is.True);

            var complete = Step(ButtonZone.A2, ButtonZone.A3, ButtonZone.A4);
            Assert.That(complete.TryConsumeChord(chord), Is.True);
            Assert.That(complete.Consumed, Is.EqualTo(chord));
            Assert.That(complete.TryConsumeChord(chord), Is.False);
            var action = new UiActionBinding(UiActionSampling.RawState, UiActionAggregation.PerSource, ButtonZone.A3);
            Assert.That(complete.TryConsume(action, UiTrigger.Held), Is.False);
            Assert.That(complete.Read(action).IsPressed, Is.True);
        }

        /// <summary>Checks that a chord cannot claim keys from a superseded publication.</summary>
        [Test]
        public void Context_ExpiredChordHasNoHeldSources()
        {
            var expired = Step(ButtonZone.P1);
            Step(ButtonZone.P1);
            Assert.That(expired.Frame.HeldSources, Is.Zero);
            Assert.That(expired.TryConsumeChord(UiInputSource.From(ButtonZone.P1).Bit), Is.False);
            Assert.That(expired.Consumed, Is.Zero);
        }

        /// <summary>Checks a repeated query cannot cancel a delayed signal already owned by the same binding.</summary>
        [Test]
        public void Context_SecondClaimDoesNotDisarmTheOwnersClick()
        {
            var action = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.A3);
            var press = Step(SensorArea.A3);
            Assert.That(press.TryConsume(action, UiTrigger.Pressed), Is.True);
            Assert.That(press.TryConsume(action, UiTrigger.Pressed), Is.False);
            var clicks = 0;
            for (var i = 0; i < 8; i++)
            {
                var idle = Step();
                if (idle.TryConsume(action, UiTrigger.ClickCompleted))
                {
                    clicks++;
                }
            }
            Assert.That(clicks, Is.EqualTo(1));
        }

        /// <summary>Checks cancellation also retires a release already published for the current frame.</summary>
        /// <param name="raw">Whether the binding reads physical status edges.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void Context_CancellingOnReleaseCannotReplayTheSameFrame(bool raw)
        {
            var sampling = raw ? UiActionSampling.RawState : UiActionSampling.ControlState;
            var action = new UiActionBinding(sampling, UiActionAggregation.PerSource, SensorArea.A3);
            var down = Step(SensorArea.A3);
            down.Read(action);
            var release = Step();
            Assert.That(release.Read(action).ReleasedThisFrame, Is.True);
            action.Cancel(release.Frame);
            Assert.That(release.TryConsume(action, UiTrigger.Released), Is.False);
        }

        /// <summary>Checks that a new hold started while unfocused does not arm a delayed confirmation on resume.</summary>
        /// <param name="raw">Whether the binding reads physical statuses.</param>
        /// <param name="initiallyHeld">Whether a previous hold existed when the view lost focus.</param>
        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void Context_PressWhileDisabledMustReleaseBeforeActing(bool raw, bool initiallyHeld)
        {
            var sampling = raw ? UiActionSampling.RawState : UiActionSampling.ControlState;
            var action = new UiActionBinding(sampling, UiActionAggregation.PerSource, SensorArea.A3);
            var initial = initiallyHeld ? Step(SensorArea.A3) : Step();
            initial.Read(action);
            action.Cancel(initial.Frame);
            Step();
            Step(SensorArea.A3);
            for (var i = 0; i < 8; i++)
            {
                var resumed = Step(SensorArea.A3);
                var sample = resumed.Read(action);
                Assert.That(sample.IsPressed || sample.PressedThisFrame || sample.ClickCompletedThisFrame, Is.False);
            }
            var released = Step();
            Assert.That(released.Read(action).ReleasedThisFrame, Is.False);
            var fresh = Step(SensorArea.A3);
            Assert.That(fresh.TryConsume(action, UiTrigger.Pressed), Is.True);
        }

        /// <summary>Checks a partial overlap leaves the other physical source available exactly once.</summary>
        [Test]
        public void Context_BlockLeavesUnrelatedSourcesAvailable()
        {
            var first = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.A3);
            var both = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.A3, SensorArea.D4);
            var context = Step(SensorArea.A3, SensorArea.D4);
            context.Block(first);
            Assert.That(context.TryConsume(first, UiTrigger.Held), Is.False);
            Assert.That(context.TryConsume(both, UiTrigger.Pressed), Is.True);
            Assert.That(context.TryConsume(both, UiTrigger.Pressed), Is.False);
        }

        /// <summary>Checks a release and the delayed confirmation cannot reach a lower view after the owner closes.</summary>
        [Test]
        public void Overlay_CapturesTheEntireInteractionUntilTheNextPress()
        {
            var stack = new UiInputStack();
            var foreground = new Probe(UiTrigger.Pressed);
            var release = new Probe(UiTrigger.Released);
            var click = new Probe(UiTrigger.ClickCompleted);
            using var lower = stack.PushOverlay(click);
            using var middle = stack.PushOverlay(release);
            var top = stack.PushOverlay(foreground);
            var press = Step(SensorArea.A3);
            Assert.That(stack.Dispatch(ref press), Is.True);
            Assert.That(foreground.Actions, Is.EqualTo(1));
            top.Dispose();
            top.Dispose();
            for (var i = 0; i < 8; i++)
            {
                var idle = Step();
                stack.Dispatch(ref idle);
            }
            Assert.That(release.Actions, Is.Zero);
            Assert.That(click.Actions, Is.Zero);
            var next = Step(SensorArea.A3);
            stack.Dispatch(ref next);
            var up = Step();
            stack.Dispatch(ref up);
            Assert.That(release.Actions, Is.EqualTo(1));
        }

        /// <summary>Checks the closing press stays owned even when disposal happens inside the handler.</summary>
        [Test]
        public void Modal_DisposedInsideHandlerDoesNotLeakItsRelease()
        {
            var stack = new UiInputStack();
            var underlying = new Probe(UiTrigger.Released);
            var modal = new Probe(UiTrigger.Pressed);
            using var bottom = stack.PushOverlay(underlying);
            var top = stack.PushModal(modal);
            modal.OnPress = top.Dispose;
            var press = Step(SensorArea.A3);
            Assert.That(stack.Dispatch(ref press), Is.False);
            var release = Step();
            Assert.That(stack.Dispatch(ref release), Is.True);
            Assert.That(underlying.Actions, Is.Zero);
            var next = Step(SensorArea.A3);
            stack.Dispatch(ref next);
            var nextRelease = Step();
            stack.Dispatch(ref nextRelease);
            Assert.That(underlying.Actions, Is.EqualTo(1));
        }

        /// <summary>Checks nested modals, observer cancellation and the return to the previously focused view.</summary>
        [Test]
        public void Modal_OnlyTheTopmostLayerReceivesEachFrame()
        {
            var stack = new UiInputStack();
            var original = new Probe(UiTrigger.Pressed);
            var modal = new Probe(UiTrigger.Pressed);
            var dialog = new Probe(UiTrigger.Pressed);
            using var bottom = stack.PushOverlay(original);
            var middle = stack.PushModal(modal);
            var top = stack.PushModal(dialog);
            var first = Step(SensorArea.A3);
            Assert.That(stack.Dispatch(ref first), Is.False);
            Assert.That(dialog.Actions, Is.EqualTo(1));
            Assert.That(modal.Deliveries, Is.Zero);
            top.Dispose();
            Assert.That(stack.Dispatch(ref first), Is.False);
            var idle = Step();
            Assert.That(stack.Dispatch(ref idle), Is.False);
            Assert.That(modal.Deliveries, Is.EqualTo(1));
            Assert.That(original.Deliveries, Is.Zero);
            middle.Dispose();
            var next = Step(SensorArea.A3);
            Assert.That(stack.Dispatch(ref next), Is.True);
            Assert.That(original.Actions, Is.EqualTo(1));
        }

        /// <summary>Checks that opening a modal inside an overlay stops the same frame before any other handler runs.</summary>
        [Test]
        public void Modal_PushedDuringDispatchDoesNotInheritTheOpeningEdge()
        {
            var stack = new UiInputStack();
            var original = new Probe(UiTrigger.Pressed);
            var dialog = new Probe(UiTrigger.Pressed);
            var opener = new Probe(UiTrigger.Pressed);
            using var bottom = stack.PushOverlay(original);
            using var top = stack.PushOverlay(opener);
            opener.OnPress = () => stack.PushModal(dialog);
            var press = Step(SensorArea.A3);
            Assert.That(stack.Dispatch(ref press), Is.False);
            Assert.That(stack.Dispatch(ref press), Is.False);
            Assert.That(dialog.Deliveries, Is.Zero);
            Assert.That(original.Deliveries, Is.Zero);
            var held = Step(SensorArea.A3);
            stack.Dispatch(ref held);
            Assert.That(dialog.Deliveries, Is.EqualTo(1));
            Assert.That(dialog.Actions, Is.Zero);
        }

        /// <summary>Checks a map cancels delayed, latched and raw inputs together without dropping the next press.</summary>
        [Test]
        public void ActionMap_CancelsEveryKindOfBindingAtOneBoundary()
        {
            var actions = new SettingInputActions();
            var first = Step(ButtonZone.A4, ButtonZone.A8, ButtonZone.A3);
            Assert.That(first.TryConsume(actions.Advanced, UiTrigger.Pressed), Is.True);
            Assert.That(first.TryConsume(actions.NextOption, UiTrigger.Held), Is.True);
            Assert.That(first.TryConsume(actions.Exit, UiTrigger.ClickCompleted), Is.False);
            actions.CancelAll(first.Frame);
            for (var i = 0; i < 8; i++)
            {
                var held = Step(ButtonZone.A4, ButtonZone.A8, ButtonZone.A3);
                Assert.That(held.TryConsume(actions.Advanced, UiTrigger.Held), Is.False);
                Assert.That(held.TryConsume(actions.NextOption, UiTrigger.Held), Is.False);
                Assert.That(held.TryConsume(actions.Exit, UiTrigger.ClickCompleted), Is.False);
            }
            var idle = Step();
            Assert.That(idle.TryConsume(actions.NextOption, UiTrigger.Released), Is.False);
            var next = Step(ButtonZone.A8, ButtonZone.A3);
            Assert.That(next.TryConsume(actions.Advanced, UiTrigger.Pressed), Is.True);
            Assert.That(next.TryConsume(actions.NextOption, UiTrigger.Held), Is.True);
        }

        /// <summary>Verifies warmed publication, scope dispatch and action sampling allocate no managed memory.</summary>
        [Test]
        public void Dispatch_WarmedFramesDoNotAllocate()
        {
            var stack = new UiInputStack();
            var view = new Probe(UiTrigger.Pressed);
            using var scope = stack.PushOverlay(view);
            var down = new UiInputSource[] { SensorArea.A3 };
            var up = Array.Empty<UiInputSource>();
            TestDelegate process = () =>
            {
                for (var i = 0; i < 128; i++)
                {
                    var context = Step(i % 2 == 0 ? down : up);
                    stack.Dispatch(ref context);
                }
            };
            process();
#if GODOT
            var baseline = GC.GetAllocatedBytesForCurrentThread();
            GC.KeepAlive(new byte[64]);
            Assert.That(GC.GetAllocatedBytesForCurrentThread(), Is.GreaterThan(baseline));
            var before = GC.GetAllocatedBytesForCurrentThread();
            process();
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
#else
            Assert.That(() =>
            {
                GC.KeepAlive(new byte[64]);
            }, Is.AllocatingGCMemory());
            Assert.That(process, Is.Not.AllocatingGCMemory());
#endif
            Assert.That(view.Actions, Is.EqualTo(128));
        }

        /// <summary>Counts deliveries separately from acquired actions.</summary>
        private sealed class Probe : IUiInputHandler
        {
            /// <summary>Contact shared by the fixture views.</summary>
            private readonly UiActionBinding _action = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.A3);

            /// <summary>Signal this view handles.</summary>
            private readonly UiTrigger _trigger;

            /// <summary>Creates a view with one input binding.</summary>
            /// <param name="trigger">The signal to claim.</param>
            internal Probe(UiTrigger trigger)
            {
                _trigger = trigger;
            }

            /// <summary>Gets or sets the action that mutates focus from a handler.</summary>
            internal Action? OnPress { get; set; }

            /// <summary>Gets the number of frames dispatched.</summary>
            internal int Deliveries { get; private set; }

            /// <summary>Gets the number of claims that succeeded.</summary>
            internal int Actions { get; private set; }

            /// <inheritdoc/>
            public void HandleInput(ref UiInputContext context)
            {
                Deliveries++;
                if (context.TryConsume(_action, _trigger))
                {
                    Actions++;
                    OnPress?.Invoke();
                }
            }

            /// <inheritdoc/>
            public void CancelInput()
            {
                _action.Cancel();
            }
        }
    }
}
