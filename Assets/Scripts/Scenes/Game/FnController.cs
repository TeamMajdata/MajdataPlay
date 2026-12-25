using MajdataPlay.IO;
using MajdataPlay.Settings;
using System;
#if !GODOT
using UnityEngine;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Game
{
    /// <summary>Recognizes gameplay shortcuts from the scene's input dispatch.</summary>
#if GODOT
    internal sealed class FnController
#else
    [DisallowMultipleComponent]
    internal sealed class FnController : MajBehaviour
#endif
    {
        /// <summary>Seconds to ignore input while entering the scene.</summary>
        private const float StartupSeconds = 1f;

        /// <summary>Continuous hold required for a four-key shortcut.</summary>
        private const float ChordSeconds = 0.5f;

        /// <summary>Whether this platform accepts a complete touch chord as an alternative to buttons.</summary>
#if UNITY_ANDROID || UNITY_IOS || GODOT_MOBILE
        private const bool UseTouchChords = true;
#else
        private const bool UseTouchChords = false;
#endif

        /// <summary>Physical sub-screen button, independent of the ring rotation.</summary>
        private static readonly ulong s_subScreen = UiInputSource.From(ButtonZone.P1).Bit;

        /// <summary>Rotated track skip binding, empty when disabled.</summary>
        private Chord _trackSkip;

        /// <summary>Rotated fast retry binding, empty when disabled.</summary>
        private Chord _fastRetry;

        /// <summary>Rotated fast practice binding, empty when disabled.</summary>
        private Chord _fastPractice;

        /// <summary>The configured P1 action and delay.</summary>
        private GameplaySubScreenClickBehaviorOption _subScreenBehavior;

        /// <summary>Contacts that must all be released after entering or regaining focus.</summary>
        private ulong _armingSources;

        /// <summary>Whether the first neutral frame has been observed.</summary>
        private bool _armed;

        /// <summary>The physical chord contributing to the current hold.</summary>
        private ulong _activeSources;

        /// <summary>Time spent holding the current chord without interruption.</summary>
        private UiHoldState _hold;

        /// <summary>Elapsed time since the controller was initialized.</summary>
        private UiHoldState _startup;

        /// <summary>Prevents duplicate dispatch from advancing a hold twice.</summary>
        private UiFrameGate _gate;

        /// <summary>The input generation in which the controller was armed.</summary>
        private uint _generation;

        /// <summary>The gameplay action selected by the current shortcut input.</summary>
        internal enum FnAction
        {
            /// <summary>No shortcut has reached its hold threshold.</summary>
            None,

            /// <summary>Skips the track using the standard practice return delay.</summary>
            TrackSkip,

            /// <summary>Skips the track using the shorter practice return transition.</summary>
            QuickTrackSkip,

            /// <summary>Restarts the current track.</summary>
            FastRetry,

            /// <summary>Opens practice selection around the current playback time.</summary>
            FastPractice,
        }

        /// <summary>Loads the shortcut settings and maps the ring to the configured screen rotation.</summary>
        /// <param name="useTouchChords">Whether all four contacts may come from the touch panel.</param>
        internal void Init(bool useTouchChords = UseTouchChords)
        {
            var settings = MajEnv.UserSettings.Game;
            var offset = (int)MajEnv.SystemSettings.Rendering.GameplayScreenRotationAngle * 2;
            var skip = new Chord(offset, useTouchChords, SensorArea.A2, SensorArea.A3, SensorArea.A6, SensorArea.A7);
            var retry = new Chord(offset, useTouchChords, SensorArea.A3, SensorArea.A4, SensorArea.A5, SensorArea.A6);
            var practice = new Chord(offset, useTouchChords, SensorArea.A7, SensorArea.A8, SensorArea.A1, SensorArea.A2);
            _armingSources = s_subScreen | skip.Sources | retry.Sources | practice.Sources;
            _trackSkip = settings.TrackSkip ? skip : default;
            _fastRetry = settings.FastRetry ? retry : default;
            _fastPractice = settings.FastPractice ? practice : default;
            _subScreenBehavior = settings.GameplaySubScreenClickBehavior;
            _startup.Cancel();
            CancelInput();
        }

        private void OnDisable()
        {
            CancelInput();
        }

        /// <summary>Discards progress and requires neutral controls before accepting another shortcut.</summary>
        internal void CancelInput()
        {
            _armed = false;
            _activeSources = 0;
            _hold.Cancel();
        }

        /// <summary>Claims the highest priority available shortcut and advances only its continuous hold.</summary>
        /// <param name="context">The scene's dispatch after higher priority input claims.</param>
        /// <param name="deltaTime">The scaled gameplay frame duration in seconds.</param>
        /// <returns>The action that reached its threshold, or none when waiting for input.</returns>
        internal FnAction UpdateInputState(ref UiInputContext context, float deltaTime)
        {
            if (!_gate.TryEnter(context.Frame))
            {
                return FnAction.None;
            }
            if (_generation != context.Frame.Generation)
            {
                _generation = context.Frame.Generation;
                CancelInput();
            }
            if (!_startup.IsAtLeast(StartupSeconds))
            {
                _startup.Advance(true, deltaTime);
                return FnAction.None;
            }
            if (!_armed)
            {
                _armed = (context.Frame.HeldSources & _armingSources) == 0;
                return FnAction.None;
            }

            var threshold = ChordSeconds;
            FnAction action;
            ulong sources;
            if (context.TryConsumeChord(s_subScreen))
            {
                sources = s_subScreen;
                var delayed = _subScreenBehavior is GameplaySubScreenClickBehaviorOption.TrackSkip_1_Sec_Delay
                    or GameplaySubScreenClickBehaviorOption.FastRetry_1_Sec_Delay;
                threshold = delayed ? 1f : 0f;
                action = _subScreenBehavior switch
                {
                    GameplaySubScreenClickBehaviorOption.TrackSkip or
                        GameplaySubScreenClickBehaviorOption.TrackSkip_1_Sec_Delay => FnAction.QuickTrackSkip,
                    GameplaySubScreenClickBehaviorOption.FastRetry or
                        GameplaySubScreenClickBehaviorOption.FastRetry_1_Sec_Delay => FnAction.FastRetry,
                    _ => FnAction.None
                };
            }
            else if (_trackSkip.TryConsume(ref context, out sources))
            {
                action = FnAction.TrackSkip;
            }
            else if (_fastRetry.TryConsume(ref context, out sources))
            {
                action = FnAction.FastRetry;
            }
            else if (_fastPractice.TryConsume(ref context, out sources))
            {
                action = FnAction.FastPractice;
            }
            else
            {
                action = FnAction.None;
            }

            if (_activeSources != sources)
            {
                _hold.Cancel();
                _activeSources = sources;
            }
            _hold.Advance(action != FnAction.None, deltaTime);
            if (!_hold.IsAtLeast(threshold))
            {
                return FnAction.None;
            }
            CancelInput();
            return action;
        }

        /// <summary>Checks the original enforced rank, personal best or combo goal.</summary>
        /// <param name="condition">The user's configured failure condition.</param>
        /// <param name="classic">Whether the round uses classic scoring.</param>
        /// <param name="history">The selected chart's best stored accuracy.</param>
        /// <param name="counter">The live judgment totals.</param>
        /// <returns>The enforced retry or skip, or no action while the target remains attainable.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The configured goal is unknown.</exception>
        internal static FnAction GetFailureAction(EnforceGameFailureCondition condition, bool classic, in Accurate history, ObjectCounter counter)
        {
            var failure = (int)condition % 2 == 0 ? FnAction.FastRetry : FnAction.TrackSkip;
            var accStats = counter.AccurateStats;
            double maxAchievement;
            if (classic)
            {
                maxAchievement = accStats.ClassicAchievement_B;
            }
            else
            {
                maxAchievement = accStats.Achievement_A;
            }
            ref readonly var judgeStats = ref counter.JudgeStats;
            switch (condition)
            {
                case EnforceGameFailureCondition.TrackSkip_S:
                case EnforceGameFailureCondition.Retry_S:
                    if (maxAchievement < 97f)
                    {
                        return failure;
                    }
                    break;
                case EnforceGameFailureCondition.TrackSkip_SS:
                case EnforceGameFailureCondition.Retry_SS:
                    if (maxAchievement < 99f)
                    {
                        return failure;
                    }
                    break;
                case EnforceGameFailureCondition.TrackSkip_SSS:
                case EnforceGameFailureCondition.Retry_SSS:
                    if (maxAchievement < 100f)
                    {
                        return failure;
                    }
                    break;
                case EnforceGameFailureCondition.TrackSkip_SSSPlus:
                case EnforceGameFailureCondition.Retry_SSSPlus:
                    if (maxAchievement < 100.5f)
                    {
                        return failure;
                    }
                    break;
                case EnforceGameFailureCondition.TrackSkip_Best:
                case EnforceGameFailureCondition.Retry_Best:
                    if (maxAchievement < (classic ? history.Classic : history.DX))
                    {
                        return failure;
                    }
                    break;
                case EnforceGameFailureCondition.TrackSkip_FC:
                case EnforceGameFailureCondition.Retry_FC:
                    if (judgeStats.TotalMissCount != 0)
                    {
                        return failure;
                    }
                    break;
                case EnforceGameFailureCondition.TrackSkip_AP:
                case EnforceGameFailureCondition.Retry_AP:
                    if (judgeStats.TotalGreatCount != 0 ||
                        judgeStats.TotalGoodCount != 0 ||
                        judgeStats.TotalMissCount != 0)
                    {
                        return failure;
                    }
                    break;
                case EnforceGameFailureCondition.Disabled:
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }
            return FnAction.None;
        }

        /// <summary>Two independent physical alternatives for a single rotated shortcut.</summary>
        private readonly struct Chord
        {
            /// <summary>Buttons that must all be held together.</summary>
            private readonly ulong _buttons;

            /// <summary>Touch contacts that must all be held together on supported platforms.</summary>
            private readonly ulong _sensors;

            /// <summary>Gets all possible contacts for the initial release check.</summary>
            internal ulong Sources => _buttons | _sensors;

            /// <summary>Builds the physical masks once at scene initialization.</summary>
            /// <param name="offset">Clockwise rotation in ring positions.</param>
            /// <param name="useTouch">Whether to include an independent touch alternative.</param>
            /// <param name="areas">Logical outer ring positions of the shortcut.</param>
            internal Chord(int offset, bool useTouch, params SensorArea[] areas)
            {
                _buttons = 0;
                _sensors = 0;
                foreach (var area in areas)
                {
                    var rotated = area.Diff(offset);
                    _buttons |= UiInputSource.From(rotated.ToButtonZone()).Bit;
                    if (useTouch)
                    {
                        _sensors |= UiInputSource.From(rotated).Bit;
                    }
                }
            }

            /// <summary>Tries buttons before touch without combining contacts from different devices.</summary>
            /// <param name="context">The live input dispatch.</param>
            /// <param name="sources">The claimed physical chord, or zero when unavailable.</param>
            /// <returns>True when one complete alternative was available.</returns>
            internal bool TryConsume(ref UiInputContext context, out ulong sources)
            {
                if (context.TryConsumeChord(_buttons))
                {
                    sources = _buttons;
                    return true;
                }
                sources = context.TryConsumeChord(_sensors) ? _sensors : 0;
                return sources != 0;
            }
        }
    }
}
