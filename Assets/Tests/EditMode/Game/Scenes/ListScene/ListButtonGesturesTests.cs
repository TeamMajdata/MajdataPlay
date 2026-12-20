using MajdataPlay.IO;
using MajdataPlay.Scenes.List;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.Scenes.ListScene
{
    /// <summary>Drives the list action map and gesture arbitration without Unity clocks or scene transitions.</summary>
    public class ListButtonGesturesTests
    {
        /// <summary>Reusable storage for deterministic input.</summary>
        private readonly UiInputFrame.Buffer _publisher = new();

        /// <summary>Button states advanced by the fixture.</summary>
        private readonly InputControlState[] _buttons = new InputControlState[UiInputSource.ButtonCount];

        /// <summary>Idle touch areas.</summary>
        private readonly InputControlState[] _sensors = new InputControlState[UiInputSource.SensorCount];

        /// <summary>The selection screen bindings.</summary>
        private readonly ListInputActions _actions = new();

        /// <summary>State of all button gestures.</summary>
        private ListButtonGestures _gestures;

        /// <summary>Current fixture frame.</summary>
        private ulong _frame;

        /// <summary>Starts each case without held contacts, pending decisions or timers.</summary>
        [SetUp]
        public void Reset()
        {
            _publisher.Invalidate();
            _actions.CancelAll(default);
            _gestures = default;
            System.Array.Clear(_buttons, 0, _buttons.Length);
        }

        /// <summary>Advances a frame with at most two simultaneously held controls.</summary>
        /// <param name="elapsed">Duration of this sample.</param>
        /// <param name="first">Primary held control.</param>
        /// <param name="second">Secondary held control.</param>
        /// <param name="online">Whether the player can log out.</param>
        /// <returns>The selected business command.</returns>
        private ListButtonCommand Step(float elapsed, ButtonZone? first = null, ButtonZone? second = null, bool online = true)
        {
            var previous = 0UL;
            var current = 0UL;
            for (var i = 0; i < _buttons.Length; i++)
            {
                var held = first == (ButtonZone)i || second == (ButtonZone)i;
                var wasHeld = _buttons[i].IsPressed;
                previous |= wasHeld ? 1UL << i : 0;
                current |= held ? 1UL << i : 0;
                _buttons[i].Update(held, held && !wasHeld, !held && wasHeld, elapsed);
            }
            var frame = _publisher.Publish(++_frame, 1, _buttons, _sensors, previous, current);
            var context = new UiInputContext(frame);
            return _gestures.Update(ref context, _actions, elapsed, true, online);
        }

        /// <summary>Checks the strict release threshold and that a completed start wins over a direction.</summary>
        /// <param name="duration">Duration of the initial hold.</param>
        /// <param name="practice">Whether the command should request practice.</param>
        [TestCase(1f, false)]
        [TestCase(1.01f, true)]
        public void StartRelease_PrioritizesTheCompletedHold(float duration, bool practice)
        {
            Step(duration, ButtonZone.A4);
            Step(0.01f);
            Step(0.1f);
            Assert.That(Step(0.01f, ButtonZone.A3), Is.EqualTo(practice ? ListButtonCommand.Practice : ListButtonCommand.Start));
        }

        /// <summary>Checks the cue plays once and the automatic practice threshold remains strict.</summary>
        [Test]
        public void StartHold_CuesOnceBeforeEnteringPractice()
        {
            Assert.That(Step(1f, ButtonZone.A4), Is.EqualTo(ListButtonCommand.None));
            Assert.That(Step(0.25f, ButtonZone.A4), Is.EqualTo(ListButtonCommand.None));
            Assert.That(Step(0.25f, ButtonZone.A4), Is.EqualTo(ListButtonCommand.PracticeCue));
            Assert.That(Step(0.1f, ButtonZone.A4), Is.EqualTo(ListButtonCommand.None));
            Assert.That(Step(0.1f, ButtonZone.A4), Is.EqualTo(ListButtonCommand.None));
            Assert.That(Step(0.1f, ButtonZone.A4), Is.EqualTo(ListButtonCommand.Practice));
        }

        /// <summary>Checks offline holds cannot log out and the online threshold includes exactly one second.</summary>
        [Test]
        public void Logout_RequiresOnlineAndOneContinuousSecond()
        {
            Assert.That(Step(2f, ButtonZone.A5, online: false), Is.EqualTo(ListButtonCommand.None));
            Step(0.1f);
            Assert.That(Step(0.5f, ButtonZone.A5), Is.EqualTo(ListButtonCommand.None));
            Assert.That(Step(0.5f, ButtonZone.A5), Is.EqualTo(ListButtonCommand.Logout));
        }

        /// <summary>Checks P1 becomes a refresh only at the inclusive hold threshold.</summary>
        [Test]
        public void Refresh_RequiresThreeContinuousSeconds()
        {
            Assert.That(Step(2.5f, ButtonZone.P1), Is.EqualTo(ListButtonCommand.None));
            Assert.That(Step(0.5f, ButtonZone.P1), Is.EqualTo(ListButtonCommand.Refresh));
        }

        /// <summary>Checks initial suppression, immediate movement and continuous directional repeat.</summary>
        [Test]
        public void Selection_RepeatsOnlyAfterNeutralAndDelay()
        {
            _gestures.SuppressSelectionUntilRelease();
            Assert.That(Step(1f, ButtonZone.A6), Is.EqualTo(ListButtonCommand.None));
            Step(0.01f);
            Assert.That(Step(0.01f, ButtonZone.A6), Is.EqualTo(ListButtonCommand.PreviousSong));
            Assert.That(Step(0.4f, ButtonZone.A6), Is.EqualTo(ListButtonCommand.None));
            Assert.That(Step(0.16f, ButtonZone.A6), Is.EqualTo(ListButtonCommand.PreviousSong));
            Step(0.01f);
            Assert.That(Step(0.01f, ButtonZone.A3, ButtonZone.A6), Is.EqualTo(ListButtonCommand.NextSong));
        }
    }
}
