#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Plays LoadingAnimController on the loading indicators of the converted scenes.</summary>
    internal static class LoadingSpinner
    {
        /// <summary>Degrees of one repetition of the source clip.</summary>
        private const float TURN = 360f;

        /// <summary>Rotates an indicator while it is visible. Like its Animator, it starts upright on every activation.</summary>
        /// <param name="indicator">A control with the exported clip speed.</param>
        internal static void Attach(Control indicator)
        {
            var duration = TURN / indicator.GetMeta("spinner_speed").AsSingle();
            Tween? motion = null;

            void Refresh()
            {
                motion.TryCancel();
                motion = null;
                indicator.RotationDegrees = 0f;
                if (!indicator.IsVisibleInTree())
                {
                    return;
                }
                // An inactive source object is exported with disabled processing, which would also pause its tween.
                motion = indicator.CreateTween().SetLoops().SetPauseMode(Tween.TweenPauseMode.Process);
                motion.TweenProperty(indicator, "rotation_degrees", TURN, duration).From(0f);
            }

            indicator.VisibilityChanged += Refresh;
            Refresh();
        }
    }
}
