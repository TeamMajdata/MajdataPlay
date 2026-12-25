using MajdataPlay.IO;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Scenes.Game
{
    /// <summary>Recognizes the one-shot touch command on the end-of-track skip prompt.</summary>
    public class SkipButton : MonoBehaviour
    {
        /// <summary>Scaled seconds before the visible prompt accepts a new press.</summary>
        private const double ActivationDelay = 1d;

        /// <summary>The three touch areas rotated with the gameplay display.</summary>
        private UiActionBinding _skip = null!;

        /// <summary>Earliest time at which the current activation accepts a press.</summary>
        private double _readyAt;

        /// <summary>Whether the current prompt has already requested the results screen.</summary>
        private bool _triggered;

        private void Awake()
        {
            var offset = (int)MajEnv.SystemSettings.Rendering.GameplayScreenRotationAngle * 2;
            _skip = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource,
                SensorArea.B4.Diff(offset), SensorArea.B5.Diff(offset), SensorArea.E5.Diff(offset));
        }

        private void OnEnable()
        {
            _readyAt = Time.timeAsDouble + ActivationDelay;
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
            if (!isActiveAndEnabled || _triggered || Time.timeAsDouble < _readyAt)
            {
                return false;
            }
            _triggered = context.TryConsume(_skip, UiTrigger.Pressed);
            return _triggered;
        }
    }
}
