using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Settings;
using MajdataPlay.Tests.Game.GamePlay.PlayMode.Support;
using NUnit.Framework;
#if GODOT
using MajdataPlay.GodotPlayer;
#else
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
#endif
using Action = MajdataPlay.Scenes.Game.FnController.FnAction;
using P1Behavior = MajdataPlay.Settings.GameplaySubScreenClickBehaviorOption;

#nullable enable
namespace MajdataPlay.Tests.Game.GamePlay.Manager
{
    /// <summary>Exercises Game shortcuts through isolated UI publications without modifying device state.</summary>
    public class FnControllerTests
    {
#if GODOT
        /// <summary>Host view used to construct the real note manager.</summary>
        private Playfield _field = null!;

        /// <summary>Detached audio channel owned by the fixture.</summary>
        private Godot.AudioStreamPlayer _audio = null!;

        /// <summary>Controller providing real contact reservation and release state.</summary>
        private NotePlayback _playback = null!;
#else
        /// <summary>Test-owned scene objects.</summary>
        private TestObjects _objects = null!;

#endif
        /// <summary>Settings restored after each case.</summary>
        private GamePlaySettingsScope _settings = null!;

        /// <summary>The scene input root.</summary>
        private GamePlayManager _manager = null!;

        /// <summary>The shortcut recognizer hosted by the manager.</summary>
        private FnController _controller = null!;

        /// <summary>Input publications isolated from the global device manager.</summary>
        private GamePlayInputFrames _input = null!;

        /// <summary>Installs an independent scene root and enables all three ring shortcuts.</summary>
        [SetUp]
        public void SetUp()
        {
            _settings = new GamePlaySettingsScope();
            _settings.UserSettings.Game.TrackSkip = true;
            _settings.UserSettings.Game.FastRetry = true;
            _settings.UserSettings.Game.FastPractice = true;
            _settings.UserSettings.Game.GameplaySubScreenClickBehavior = P1Behavior.TrackSkip_1_Sec_Delay;
            _settings.SetDeltaTime(0.25f);
            _input = new GamePlayInputFrames();
#if GODOT
            _manager = new GamePlayManager();
            _controller = new FnController();
            _field = new Playfield();
            _audio = new Godot.AudioStreamPlayer();
            _playback = new NotePlayback(_field, _audio, default, null);
#else
            _objects = new TestObjects();
            _manager = _objects.Add<GamePlayManager>();
            _controller = _manager.gameObject.AddComponent<FnController>();
#endif
            _controller.Init();
            PrivateMember.SetField(_manager, "_fnController", _controller);
        }

        /// <summary>Destroys the scene objects and restores the settings.</summary>
        [TearDown]
        public void TearDown()
        {
#if GODOT
            _playback.Dispose();
            _audio.Free();
            _field.Free();
#else
            _objects.Dispose();
#endif
            _settings.Dispose();
        }

        /// <summary>Checks all three logical chords against rotated button and touch inputs.</summary>
        /// <param name="rotation">Screen rotation applied at initialization.</param>
        /// <param name="skip">Physical skip positions.</param>
        /// <param name="retry">Physical retry positions.</param>
        /// <param name="practice">Physical practice positions.</param>
        [TestCase(GameplayScreenRotationAngleOption.Zero, "2367", "3456", "7812")]
        [TestCase(GameplayScreenRotationAngleOption._90, "4581", "5678", "1234")]
        [TestCase(GameplayScreenRotationAngleOption._180, "6723", "7812", "3456")]
        [TestCase(GameplayScreenRotationAngleOption._270, "8145", "1234", "5678")]
        public void Initialize_MapsButtonsAndSensorsForScreenRotation(
            GameplayScreenRotationAngleOption rotation, string skip, string retry, string practice)
        {
            _settings.SystemSettings.Rendering.GameplayScreenRotationAngle = rotation;
            _controller.Init(useTouchChords: true);
            Arm();
            foreach (var (keys, action) in new[] { (skip, Action.TrackSkip), (retry, Action.FastRetry), (practice, Action.FastPractice) })
            {
                Assert.That(Step(keys, elapsed: 0.5f), Is.EqualTo(action));
                Step();
                Assert.That(Step(sensors: keys, elapsed: 0.5f), Is.EqualTo(action));
                Step();
            }
        }

        /// <summary>Checks that ending a run cancels its partial hold before the next dispatch.</summary>
        [Test]
        public void UpdateInputState_ResetsAfterGameplayEnded()
        {
            Arm();
            Step("2367");
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Ended);
            var context = Publish("2367");
            ((IUiInputHandler)_manager).HandleInput(ref context);
            Assert.That(context.Consumed, Is.Zero);
            Assert.That(Step("2367", elapsed: 1f), Is.EqualTo(Action.None));
            Step();
            Assert.That(Step("2367", elapsed: 0.5f), Is.EqualTo(Action.TrackSkip));
        }

        /// <summary>Checks that the root accepts a chord in each previously supported state.</summary>
        /// <param name="state">The current gameplay stage.</param>
        [TestCase(GamePlayStatus.Start)]
        [TestCase(GamePlayStatus.Loading)]
        [TestCase(GamePlayStatus.Running)]
        [TestCase(GamePlayStatus.Blocking)]
        [TestCase(GamePlayStatus.WaitForEnd)]
        public void UpdateInputState_ArmsAfterTheKeysAreReleased(GamePlayStatus state)
        {
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), state);
            Arm();
            var context = Publish("2367");
            ((IUiInputHandler)_manager).HandleInput(ref context);
            Assert.That(context.Consumed, Is.EqualTo(context.Frame.HeldSources));
            Assert.That(_manager.State, Is.EqualTo(state));
        }

        /// <summary>Checks that every ring button and P1 must be released after the startup delay.</summary>
        /// <param name="button">The button carried into the scene.</param>
        [TestCase(ButtonZone.A1)]
        [TestCase(ButtonZone.A2)]
        [TestCase(ButtonZone.A3)]
        [TestCase(ButtonZone.A4)]
        [TestCase(ButtonZone.A5)]
        [TestCase(ButtonZone.A6)]
        [TestCase(ButtonZone.A7)]
        [TestCase(ButtonZone.A8)]
        [TestCase(ButtonZone.P1)]
        public void UpdateInputState_WaitsForInheritedButtonHoldToBeReleased(ButtonZone button)
        {
            var inherited = button == ButtonZone.P1 ? "P" : ((int)button + 1).ToString();
            Step(inherited, elapsed: 1f);
            Step(inherited);
            Assert.That(Step("12345678P", elapsed: 1f), Is.EqualTo(Action.None));
            Step();
            Assert.That(Step("2367", elapsed: 0.5f), Is.EqualTo(Action.TrackSkip));
        }

        /// <summary>Checks the inclusive threshold and one command per uninterrupted hold.</summary>
        /// <param name="combination">Physical ring keys.</param>
        /// <param name="expectedAction">The command expected at the threshold.</param>
        [TestCase("2367", Action.TrackSkip)]
        [TestCase("3456", Action.FastRetry)]
        [TestCase("7812", Action.FastPractice)]
        public void UpdateInputState_RequiresHalfSecondForCombinations(string combination, object expectedAction)
        {
            Arm();
            Assert.That(Step(combination), Is.EqualTo(Action.None));
            Assert.That(Step(combination), Is.EqualTo(expectedAction));
            Assert.That(Step(combination, elapsed: 1f), Is.EqualTo(Action.None));
        }

        /// <summary>Checks that a missing contact resets the current hold.</summary>
        [Test]
        public void UpdateInputState_ResetsCombinationHoldOnRelease()
        {
            Arm();
            Step("2367");
            Step("237");
            Assert.That(Step("2367"), Is.EqualTo(Action.None));
            Assert.That(Step("2367"), Is.EqualTo(Action.TrackSkip));
        }

        /// <summary>Checks that changing chords or input device starts a new hold.</summary>
        [Test]
        public void UpdateInputState_ResetsPreviousCombinationWhenSwitching()
        {
            _controller.Init(useTouchChords: true);
            Arm();
            Step("2367");
            Assert.That(Step("3456"), Is.EqualTo(Action.None));
            Assert.That(Step(sensors: "3456"), Is.EqualTo(Action.None));
            Assert.That(Step(sensors: "3456"), Is.EqualTo(Action.FastRetry));
        }

        /// <summary>Checks that disabling a chord leaves its physical input unclaimed.</summary>
        /// <param name="combination">The disabled chord.</param>
        [TestCase("2367")]
        [TestCase("3456")]
        [TestCase("7812")]
        public void UpdateInputState_IgnoresDisabledCombinations(string combination)
        {
            _settings.UserSettings.Game.TrackSkip = false;
            _settings.UserSettings.Game.FastRetry = false;
            _settings.UserSettings.Game.FastPractice = false;
            _controller.Init();
            Arm();
            var context = Publish(combination);
            Assert.That(_controller.UpdateInputState(ref context, 1f), Is.EqualTo(Action.None));
            Assert.That(context.Consumed, Is.Zero);
        }

        /// <summary>Checks priority and that only the selected chord is claimed.</summary>
        /// <param name="skip">Enables track skip.</param>
        /// <param name="retry">Enables fast retry.</param>
        /// <param name="expectedAction">Highest priority enabled command.</param>
        [TestCase(true, true, Action.TrackSkip)]
        [TestCase(false, true, Action.FastRetry)]
        [TestCase(false, false, Action.FastPractice)]
        public void UpdateInputState_PrioritizesEnabledCombinations(bool skip, bool retry, object expectedAction)
        {
            _settings.UserSettings.Game.TrackSkip = skip;
            _settings.UserSettings.Game.FastRetry = retry;
            _controller.Init();
            Arm();
            var context = Publish("12345678");
            Assert.That(_controller.UpdateInputState(ref context, 0.5f), Is.EqualTo(expectedAction));
            Assert.That(context.Consumed, Is.EqualTo(Mask(skip ? "2367" : retry ? "3456" : "7812")));
        }

        /// <summary>Checks that immediate P1 actions work independently of ring settings.</summary>
        /// <param name="behavior">Sub-screen setting.</param>
        /// <param name="expectedAction">Expected command.</param>
        [TestCase(P1Behavior.TrackSkip, Action.QuickTrackSkip)]
        [TestCase(P1Behavior.FastRetry, Action.FastRetry)]
        public void UpdateInputState_TriggersImmediateSubScreenAction(P1Behavior behavior, object expectedAction)
        {
            _settings.UserSettings.Game.TrackSkip = false;
            _settings.UserSettings.Game.FastRetry = false;
            _settings.UserSettings.Game.GameplaySubScreenClickBehavior = behavior;
            _controller.Init();
            Arm();
            Assert.That(Step("P"), Is.EqualTo(expectedAction));
        }

        /// <summary>Checks the inclusive one-second P1 threshold and priority over the ring.</summary>
        /// <param name="behavior">Sub-screen setting.</param>
        /// <param name="expectedAction">Expected command.</param>
        [TestCase(P1Behavior.TrackSkip_1_Sec_Delay, Action.QuickTrackSkip)]
        [TestCase(P1Behavior.FastRetry_1_Sec_Delay, Action.FastRetry)]
        public void UpdateInputState_PrioritizesDelayedSubScreenAction(P1Behavior behavior, object expectedAction)
        {
            _settings.UserSettings.Game.GameplaySubScreenClickBehavior = behavior;
            _controller.Init();
            Arm();
            Assert.That(Step("P12345678", elapsed: 0.75f), Is.EqualTo(Action.None));
            Assert.That(Step("P12345678"), Is.EqualTo(expectedAction));
        }

        /// <summary>Checks that P1 and a ring chord cannot borrow each other's partial hold.</summary>
        [Test]
        public void UpdateInputState_ReleasingP1RestartsTheRingHold()
        {
            Arm();
            Step("2367");
            Step("P2367", elapsed: 0.75f);
            Assert.That(Step("2367"), Is.EqualTo(Action.None));
            Assert.That(Step("P2367"), Is.EqualTo(Action.None));
            Assert.That(Step("2367"), Is.EqualTo(Action.None));
            Assert.That(Step("2367"), Is.EqualTo(Action.TrackSkip));
        }

        /// <summary>Checks that disabled P1 still takes priority over the ring.</summary>
        [Test]
        public void UpdateInputState_DisabledSubScreenDoesNotFallThroughToCombinations()
        {
            _settings.UserSettings.Game.GameplaySubScreenClickBehavior = P1Behavior.None;
            _controller.Init();
            Arm();
            Assert.That(Step("P2367", elapsed: 2f), Is.EqualTo(Action.None));
        }

        /// <summary>Checks both platform policies without requiring a mobile device.</summary>
        /// <param name="enabled">Whether a complete touch chord is supported.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void UpdateInputState_UsesTouchCombinationsOnlyOnMobile(bool enabled)
        {
            _controller.Init(enabled);
            Arm();
            var action = Step(sensors: "2367", elapsed: 0.5f);
            Assert.That(action, Is.EqualTo(enabled ? Action.TrackSkip : Action.None));
        }

        /// <summary>Checks that partial button and touch sets cannot be combined on mobile.</summary>
        [Test]
        public void UpdateInputState_RequiresOneCompleteInputSource()
        {
            _controller.Init(useTouchChords: true);
            Arm();
            Assert.That(Step("23", "67", 1f), Is.EqualTo(Action.None));
        }

        /// <summary>Checks that the start delay and arming frame are both required.</summary>
        [Test]
        public void UpdateInputState_WaitsOneSecondBeforeArming()
        {
            for (var i = 0; i < 4; i++)
            {
                Step();
            }
            Assert.That(Step("7812", elapsed: 1f), Is.EqualTo(Action.None));
            Step();
            Assert.That(Step("7812", elapsed: 0.5f), Is.EqualTo(Action.FastPractice));
        }

        /// <summary>Checks that a replacement frame or second dispatch cannot advance a hold twice.</summary>
        [Test]
        public void UpdateInputState_RejectsDuplicateAndExpiredPublications()
        {
            Arm();
            var first = Publish("3456");
            Assert.That(_controller.UpdateInputState(ref first, 0.25f), Is.EqualTo(Action.None));
            var duplicate = new UiInputContext(first.Frame);
            Assert.That(_controller.UpdateInputState(ref duplicate, 0.25f), Is.EqualTo(Action.None));
            var next = Publish("3456");
            Assert.That(_controller.UpdateInputState(ref duplicate, 1f), Is.EqualTo(Action.None));
            Assert.That(_controller.UpdateInputState(ref next, 0.25f), Is.EqualTo(Action.FastRetry));
        }

        /// <summary>Checks loss of focus and device generation changes during a hold.</summary>
        /// <param name="reset">Whether the device generation changes instead of an explicit cancellation.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void UpdateInputState_RequiresReleaseAfterFocusLoss(bool reset)
        {
            Arm();
            Step("P", elapsed: 0.75f);
            if (reset)
            {
                _input.Generation++;
            }
            else
            {
                ((IUiInputHandler)_manager).CancelInput();
            }
            Assert.That(Step("P", elapsed: 1f), Is.EqualTo(Action.None));
            Step();
            Assert.That(Step("P", elapsed: 1f), Is.EqualTo(Action.QuickTrackSkip));
        }

        /// <summary>Checks that note ownership is applied before an otherwise winning shortcut in the same frame.</summary>
        [Test]
        public void GameRoot_NoteReservationInterruptsTheChordAtItsThreshold()
        {
#if GODOT
            var notes = _playback.Input;
#else
            var notes = _objects.Add<NoteManager>();
#endif
            PrivateMember.SetField(_manager, "_noteManager", notes);
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Running);
            Arm();
            Step("2367");
            notes.ReportHoldInput(SensorArea.A2, ButtonZone.A2);
            var context = Publish("2367");
            ((IUiInputHandler)_manager).HandleInput(ref context);
            Assert.That(context.Consumed, Is.EqualTo(Mask("2", "2")));
            Assert.That(_manager.State, Is.EqualTo(GamePlayStatus.Running));

            notes.Clear();
            var next = Publish("2367");
            notes.BlockUiInput(ref next);
            Assert.That(next.Consumed, Is.Zero);
            Assert.That(_controller.UpdateInputState(ref next, 0.25f), Is.EqualTo(Action.None));
            Assert.That(Step("2367"), Is.EqualTo(Action.TrackSkip));
        }

        /// <summary>Checks that blocking a higher priority chord leaves unrelated combinations and P1 usable.</summary>
        [Test]
        public void UpdateInputState_ClaimsOnlyAnUnblockedAlternative()
        {
            Arm();
            var context = Publish("12345678");
            context.BlockSources(Mask("2", "2"));
            Assert.That(_controller.UpdateInputState(ref context, 0.5f), Is.EqualTo(Action.FastRetry));
            Assert.That(context.Consumed, Is.EqualTo(Mask("23456", "2")));
            Step();
            var subScreen = Publish("P12345678");
            subScreen.BlockSources(Mask("12345678", "12345678"));
            Assert.That(_controller.UpdateInputState(ref subScreen, 1f), Is.EqualTo(Action.QuickTrackSkip));
        }

        /// <summary>Checks that manual start accepts a fresh A4 edge and cannot carry it into a retry.</summary>
        /// <param name="touch">Whether the start contact is on the touch panel.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void GameRoot_ManualStartWaitsForANewUnclaimedPress(bool touch)
        {
            var root = (IUiInputHandler)_manager;
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Loading);
            Arm();
            PrivateMember.SetField(_manager, "_waitingForManualStart", true);
            var buttons = touch ? "" : "4";
            var sensors = touch ? "4" : "";
            var blocked = Publish(buttons, sensors);
            blocked.BlockSources(blocked.Frame.HeldSources);
            root.HandleInput(ref blocked);
            var held = Publish(buttons, sensors);
            root.HandleInput(ref held);
            Assert.That(PrivateMember.GetField<bool>(_manager, "_waitingForManualStart"), Is.True);

            var release = Publish("");
            root.HandleInput(ref release);
            var start = Publish(buttons, sensors);
            root.HandleInput(ref start);
            Assert.That(start.Consumed, Is.EqualTo(start.Frame.HeldSources));
            Assert.That(PrivateMember.GetField<bool>(_manager, "_waitingForManualStart"), Is.False);
            Assert.That(Step("3456", elapsed: 1f), Is.EqualTo(Action.None));
            Step();
            Assert.That(Step("3456", elapsed: 0.5f), Is.EqualTo(Action.FastRetry));
        }

        /// <summary>Measures the warmed note reservation and shortcut path across changing physical chords.</summary>
        [Test]
        public void GameRoot_HoldReservationsAndChordChangesDoNotAllocate()
        {
#if GODOT
            var notes = _playback.Input;
#else
            var notes = _objects.Add<NoteManager>();
#endif
            PrivateMember.SetField(_manager, "_noteManager", notes);
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Running);
            var root = (IUiInputHandler)_manager;
            var blocked = Mask("2367");
            var retry = Mask("3456");
            Arm();

            TestDelegate dispatch = () =>
            {
                for (var i = 0; i < 128; i++)
                {
                    notes.ReportHoldInput(SensorArea.A2, ButtonZone.A2);
                    var context = new UiInputContext(_input.Publish(i % 2 == 0 ? blocked : retry));
                    root.HandleInput(ref context);
                }
            };
            dispatch();
#if GODOT
            var before = System.GC.GetAllocatedBytesForCurrentThread();
            dispatch();
            var allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
#else
            Assert.That(dispatch, Is.Not.AllocatingGCMemory());
#endif
            Assert.That(_manager.State, Is.EqualTo(GamePlayStatus.Running));
        }

        /// <summary>Completes the startup delay and publishes a released frame.</summary>
        private void Arm()
        {
            Step(elapsed: 1f);
            Step();
        }

        /// <summary>Simulates one publication and advances the shortcut recognizer.</summary>
        /// <param name="buttons">Ring positions and P for the sub-screen button.</param>
        /// <param name="sensors">Outer touch positions.</param>
        /// <param name="elapsed">Gameplay frame duration in seconds.</param>
        /// <returns>The recognized command.</returns>
        private Action Step(string buttons = "", string sensors = "", float elapsed = 0.25f)
        {
            var context = Publish(buttons, sensors);
            return _controller.UpdateInputState(ref context, elapsed);
        }

        /// <summary>Publishes raw contacts without touching the global input manager.</summary>
        /// <param name="buttons">Button positions.</param>
        /// <param name="sensors">Touch positions.</param>
        /// <returns>A context scoped to this frame.</returns>
        private UiInputContext Publish(string buttons, string sensors = "")
        {
            return new UiInputContext(_input.Publish(Mask(buttons, sensors)));
        }

        /// <summary>Encodes the specified device states in cabinet order.</summary>
        /// <param name="buttons">Button positions.</param>
        /// <param name="sensors">Touch positions.</param>
        /// <returns>The global physical contact mask.</returns>
        private static ulong Mask(string buttons, string sensors = "")
        {
            return GamePlayInputFrames.Buttons(buttons) | GamePlayInputFrames.Sensors(sensors);
        }
    }
}
