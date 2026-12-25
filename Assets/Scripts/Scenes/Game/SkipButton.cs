using MajdataPlay.IO;
#if !GODOT
using UnityEngine;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Game
{
    /// <summary>Recognizes the one-shot touch command on the end-of-track skip prompt.</summary>
#if GODOT
    internal sealed class SkipButton
#else
    public class SkipButton : MonoBehaviour
#endif
    {
        /// <summary>Scaled seconds before the visible prompt accepts a new press.</summary>
        private const double ActivationDelay = 1d;

        /// <summary>The three touch areas rotated with the gameplay display.</summary>
        private UiActionBinding _skip = null!;

        /// <summary>Earliest time at which the current activation accepts a press.</summary>
        private double _readyAt;

        /// <summary>Whether the current prompt has already requested the results screen.</summary>
        private bool _triggered;

#if GODOT
        /// <summary>Arms the converted prompt when the original game controller makes it visible.</summary>
        internal SkipButton()
        {
            Awake();
            OnEnable();
        }

        /// <summary>Gets the scaled player clock used for activation.</summary>
        private static double Now => MajTimeline.Time.TotalSeconds;
#else
        /// <summary>Gets the scaled scene time in the Unity player.</summary>
        private static double Now => Time.timeAsDouble;
#endif
        private void Awake()
        {
            var offset = (int)MajEnv.SystemSettings.Rendering.GameplayScreenRotationAngle * 2;
            _skip = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource,
                SensorArea.B4.Diff(offset), SensorArea.B5.Diff(offset), SensorArea.E5.Diff(offset));
        }

        private void OnEnable()
        {
            _readyAt = Now + ActivationDelay;
            _triggered = false;
        }

        private void OnDisable()
        {
            _skip.Cancel();
        }

        /// <summary>Claims a new press after the prompt has been visible for one second.</summary>
        /// <param name="context">The scene dispatch after note judgment.</param>
        /// <returns>True once per activation when the scene should finish the track.</returns>
        internal bool TryConsume(ref UiInputContext context)
        {
#if !GODOT
            if (!isActiveAndEnabled)
            {
                return false;
            }
#endif
            if (_triggered || Now < _readyAt)
            {
                return false;
            }
            _triggered = context.TryConsume(_skip, UiTrigger.Pressed);
            return _triggered;
        }
    }
}
