using System.Collections;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Settings;
using MajdataPlay.Tests.Game.Notes.PlayMode.Support;
using NUnit.Framework;
using UnityEngine.TestTools;
using FnAction = MajdataPlay.Scenes.Game.FnController.FnAction;

#nullable enable
namespace MajdataPlay.Tests.Game.Notes.PlayMode
{
    /// <summary>Runs real note judgment and gameplay shortcuts against the same simulated contacts.</summary>
    public class HoldShortcutTests
    {
        /// <summary>Scene objects and the note controller's chart clock.</summary>
        private GameplayRig _rig = null!;

        /// <summary>The real gameplay shortcut recognizer.</summary>
        private FnController _shortcuts = null!;

        /// <summary>Reusable storage for isolated UI publications.</summary>
        private readonly UiInputFrame.Buffer _frames = new();

        /// <summary>Button states for the simulated publication.</summary>
        private readonly InputControlState[] _buttons = new InputControlState[UiInputSource.ButtonCount];

        /// <summary>Touch states for the simulated publication.</summary>
        private readonly InputControlState[] _sensors = new InputControlState[UiInputSource.SensorCount];

        /// <summary>Monotonically increasing publication number.</summary>
        private ulong _frame;

        /// <summary>The contacts held on the previous frame.</summary>
        private ulong _previous;

        /// <summary>Sources claimed by the notes before shortcut recognition.</summary>
        private ulong _blocked;

        /// <summary>Installs a real note loop with both input alternatives enabled.</summary>
        /// <returns>The coroutine waiting for the scene services to start.</returns>
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _frame = 0;
            _previous = 0;
            _rig = new GameplayRig();
            _rig.ClearInput();
            var settings = _rig.Environment.UserSettings.Game;
            settings.TrackSkip = true;
            settings.FastRetry = true;
            settings.FastPractice = true;
            settings.GameplaySubScreenClickBehavior = GameplaySubScreenClickBehaviorOption.TrackSkip_1_Sec_Delay;
            _shortcuts = _rig.Objects.Add<FnController>();
            _shortcuts.Init(useTouchChords: true);
            yield return null;
        }

        /// <summary>Releases the notes and restores input and settings.</summary>
        [TearDown]
        public void TearDown()
        {
            _rig.Dispose();
        }

        /// <summary>Checks the head window, body, tail and continued press without stealing the note judgment.</summary>
        /// <returns>The coroutine waiting for the spawned hold to start.</returns>
        [UnityTest]
        public IEnumerator Hold_BlocksUntilReleaseAndKeepsPerfectJudgment()
        {
            var hold = _rig.SpawnHold(GameplayRig.HoldInfo(startPos: 2));
            yield return null;
            Arm();
            Assert.That(_blocked, Is.Zero);
            var skip = Buttons("2367");
            var reserved = Buttons("2") | Sensors("2");
            Step(0.95f, 0);
            Assert.That(_blocked, Is.EqualTo(reserved));

            Assert.That(Step(1f, skip), Is.EqualTo(FnAction.None));
            Assert.That(_blocked, Is.EqualTo(reserved));
            Assert.That(_rig.NoteManager.GetButtonStatusInThisFrame(ButtonZone.A2), Is.EqualTo(SwitchStatus.On));
            Assert.That(Step(1.5f, skip), Is.EqualTo(FnAction.None));
            Assert.That(Step(2f, skip), Is.EqualTo(FnAction.None));
            Assert.That(hold.State, Is.EqualTo(NoteStatus.End));
            Assert.That(_rig.Counter.JudgeStats.HoldCriticalCount, Is.EqualTo(1));
            Assert.That(Step(2.6f, skip), Is.EqualTo(FnAction.None));
            Assert.That(_blocked, Is.EqualTo(Buttons("2")));

            Step(2.7f, Buttons("367"));
            Assert.That(Step(2.8f, skip, 0.25f), Is.EqualTo(FnAction.None));
            Assert.That(_blocked, Is.Zero);
            Assert.That(Step(3.05f, skip, 0.25f), Is.EqualTo(FnAction.TrackSkip));
        }

        /// <summary>Checks that a short hold entering the head window interrupts a nearly complete shortcut.</summary>
        /// <returns>The coroutine waiting for the spawned hold to start.</returns>
        [UnityTest]
        public IEnumerator ShortHold_InterruptsRetryEvenWithoutAScoredBody()
        {
            _rig.SpawnHold(GameplayRig.HoldInfo(startPos: 4, length: 0.1f));
            yield return null;
            Arm();
            var retry = Buttons("3456");
            Assert.That(Step(0.7f, retry, 0.25f), Is.EqualTo(FnAction.None));
            Assert.That(_blocked, Is.Zero);
            Assert.That(Step(0.95f, retry, 0.25f), Is.EqualTo(FnAction.None));
            Assert.That(_blocked, Is.EqualTo(Buttons("4") | Sensors("4")));
        }

        /// <summary>Checks that overlapping reservations are independent and P1 stays usable.</summary>
        /// <returns>The coroutine waiting for both holds to start.</returns>
        [UnityTest]
        public IEnumerator ConcurrentHolds_BlockOnlyTheirOwnPositions()
        {
            _rig.SpawnHold(GameplayRig.HoldInfo(startPos: 1, length: 0.5f));
            _rig.SpawnHold(GameplayRig.HoldInfo(startPos: 4, length: 2f));
            yield return null;
            Arm();
            Assert.That(Step(1f, Buttons("78124")), Is.EqualTo(FnAction.None));
            Assert.That(_blocked, Is.EqualTo(Buttons("14") | Sensors("14")));
            Step(1.5f, Buttons("4"));
            Assert.That(Step(1.65f, Buttons("3456")), Is.EqualTo(FnAction.None));
            Assert.That(_blocked, Is.EqualTo(Buttons("4") | Sensors("4")));
            Assert.That(Step(1.8f, Buttons("4") | Sensors("7812")), Is.EqualTo(FnAction.FastPractice));
            Step(2f, 0);
            Assert.That(Step(2.1f, UiInputSource.From(ButtonZone.P1).Bit, 1f), Is.EqualTo(FnAction.QuickTrackSkip));
        }

        /// <summary>Checks that ending one hold cannot free an overlapping hold on the same physical key.</summary>
        /// <returns>The coroutine waiting for the two holds to start.</returns>
        [UnityTest]
        public IEnumerator OverlappingHolds_KeepTheSameKeyReserved()
        {
            var first = _rig.SpawnHold(GameplayRig.HoldInfo(startPos: 2, length: 0.6f));
            var second = _rig.SpawnHold(GameplayRig.HoldInfo(startPos: 2, timing: 1.5f, length: 1f, index: 1));
            yield return null;
            Arm();
            Step(1f, Buttons("2"));
            Step(1.45f, 0);
            Step(1.5f, Buttons("2"));
            Step(1.6f, 0);
            Assert.That(first.State, Is.EqualTo(NoteStatus.End));
            Assert.That(second.State, Is.Not.EqualTo(NoteStatus.End));
            Assert.That(Step(2f, Buttons("2367")), Is.EqualTo(FnAction.None));
            Assert.That(_blocked, Is.EqualTo(Buttons("2") | Sensors("2")));
        }

        /// <summary>Checks that classic holds reserve the tail extension and release promptly on the actual end.</summary>
        /// <returns>The coroutine waiting for the classic hold to start.</returns>
        [UnityTest]
        public IEnumerator ClassicHold_UsesTheJudgedReleaseInsteadOfTheVisualTail()
        {
            _rig.UserSettings.Judge.Mode = JudgeModeOption.Classic;
            var hold = _rig.SpawnHold(GameplayRig.HoldInfo(startPos: 8));
            yield return null;
            Arm();
            Step(1f, Buttons("8"));
            Assert.That(Step(2.05f, Buttons("7812")), Is.EqualTo(FnAction.None));
            Assert.That(hold.State, Is.Not.EqualTo(NoteStatus.End));
            Step(2.1f, Buttons("712"));
            Assert.That(hold.State, Is.EqualTo(NoteStatus.End));
            Assert.That(Step(2.6f, Buttons("7812")), Is.EqualTo(FnAction.FastPractice));
        }

        /// <summary>Checks that a note uses its physical position exactly once after rotating the screen.</summary>
        /// <returns>The coroutine waiting for the spawned hold to start.</returns>
        [UnityTest]
        public IEnumerator RotatedHold_BlocksBothInputAlternativesAtThePhysicalPosition()
        {
            _rig.Environment.SystemSettings.Rendering.GameplayScreenRotationAngle = GameplayScreenRotationAngleOption._90;
            _shortcuts.Init(useTouchChords: true);
            _rig.SpawnHold(GameplayRig.HoldInfo(startPos: 4, length: 2f));
            yield return null;
            Arm();
            Assert.That(Step(1f, Sensors("4581")), Is.EqualTo(FnAction.None));
            Assert.That(Step(1.5f, Buttons("4581")), Is.EqualTo(FnAction.None));
            Assert.That(_blocked, Is.EqualTo(Buttons("4") | Sensors("4")));
            Assert.That(Step(2f, Buttons("45678")), Is.EqualTo(FnAction.FastRetry));
        }

        /// <summary>Checks that sensor-only TouchHold reserves its own area and leaves the button ring untouched.</summary>
        /// <returns>The coroutine waiting for the touch holds to start.</returns>
        [UnityTest]
        public IEnumerator TouchHold_ReservesOnlySupportedInputs()
        {
            _rig.SpawnTouchHold(GameplayRig.TouchHoldInfo(SensorArea.A8));
            _rig.SpawnTouchHold(GameplayRig.TouchHoldInfo(SensorArea.B4));
            yield return null;
            Arm();
            var sensors = Sensors("7812") | UiInputSource.From(SensorArea.B4).Bit;
            Assert.That(Step(1f, sensors), Is.EqualTo(FnAction.None));
            Assert.That(_blocked, Is.EqualTo(Sensors("8") | UiInputSource.From(SensorArea.B4).Bit));
            Assert.That(Step(1.5f, sensors | Buttons("7812")), Is.EqualTo(FnAction.FastPractice));
        }

#if !(UNITY_ANDROID || UNITY_IOS)
        /// <summary>Checks that an outer TouchHold also reserves its accepted ring button.</summary>
        /// <returns>The coroutine waiting for the touch hold to start.</returns>
        [UnityTest]
        public IEnumerator TouchHold_WithButtonRing_ReservesTheButton()
        {
            _rig.Controller.SetMods(AutoplayModeOption.Disable, buttonRingForTouch: true);
            _rig.SpawnTouchHold(GameplayRig.TouchHoldInfo(SensorArea.A3));
            yield return null;
            Arm();
            Assert.That(Step(1f, Buttons("3456")), Is.EqualTo(FnAction.None));
            Assert.That(_blocked, Is.EqualTo(Sensors("3") | Buttons("3")));
        }
#endif

        /// <summary>Checks that mines and automatic holds do not take the player's physical controls.</summary>
        /// <returns>The coroutine waiting for the spawned notes to start.</returns>
        [UnityTest]
        public IEnumerator MinesAndAutoplay_DoNotReserveShortcutInput()
        {
            _rig.SpawnHold(GameplayRig.HoldInfo(startPos: 2, isMine: true));
            _rig.Controller.SetMods(AutoplayModeOption.Enable);
            _rig.SpawnHold(GameplayRig.HoldInfo(startPos: 3));
            _rig.SpawnTouchHold(GameplayRig.TouchHoldInfo(SensorArea.A6));
            yield return null;
            Arm();
            Assert.That(Step(1f, Buttons("2367")), Is.EqualTo(FnAction.TrackSkip));
            Assert.That(_blocked, Is.Zero);
        }

        /// <summary>Finishes startup and supplies a neutral frame while the notes are still approaching.</summary>
        private void Arm()
        {
            Step(0f, 0, 1f);
            Step(0.1f, 0);
        }

        /// <summary>Runs note judgment, applies reservations and then processes gameplay UI.</summary>
        /// <param name="time">The simulated chart time in seconds.</param>
        /// <param name="held">Physical contacts for both the notes and the UI.</param>
        /// <param name="elapsed">Elapsed seconds for the shortcut timer.</param>
        /// <returns>The action recognized after note input reservations.</returns>
        private FnAction Step(float time, ulong held, float elapsed = 0.5f)
        {
            for (var i = 0; i < UiInputSource.SourceCount; i++)
            {
                var bit = 1UL << i;
                var before = (_previous & bit) != 0;
                var now = (held & bit) != 0;
                var previous = before ? SwitchStatus.On : SwitchStatus.Off;
                var current = now ? SwitchStatus.On : SwitchStatus.Off;
                if (i < _buttons.Length)
                {
                    _rig.SetButton((ButtonZone)i, previous, current);
                    _buttons[i].Update(now, now && !before, before && !now, elapsed);
                }
                else
                {
                    var sensor = i - _buttons.Length;
                    _rig.SetSensor((SensorArea)sensor, previous, current);
                    _sensors[sensor].Update(now, now && !before, before && !now, elapsed);
                }
            }
            var frame = _frames.Publish(++_frame, 1, _buttons, _sensors, _previous, held);
            _previous = held;
            _rig.Step(time);
            var context = new UiInputContext(frame);
            _rig.NoteManager.BlockUiInput(ref context);
            _blocked = context.Consumed;
            return _shortcuts.UpdateInputState(ref context, elapsed);
        }

        /// <summary>Combines the specified ring button positions.</summary>
        /// <param name="positions">One-based ring position digits.</param>
        /// <returns>The button mask in cabinet order.</returns>
        private static ulong Buttons(string positions)
        {
            var mask = 0UL;
            foreach (var position in positions)
            {
                mask |= UiInputSource.From((ButtonZone)(position - '1')).Bit;
            }
            return mask;
        }

        /// <summary>Combines the specified outer touch positions.</summary>
        /// <param name="positions">One-based outer touch position digits.</param>
        /// <returns>The sensor mask in cabinet order.</returns>
        private static ulong Sensors(string positions)
        {
            var mask = 0UL;
            foreach (var position in positions)
            {
                mask |= UiInputSource.From((SensorArea)(position - '1')).Bit;
            }
            return mask;
        }
    }
}
