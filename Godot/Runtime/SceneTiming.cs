#nullable enable
using Godot;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Adapts the Unity player loop waits used by shared controllers to the Godot scene tree.</summary>
    internal static class SceneTiming
    {
        /// <summary>Maximum Allowed Timestep of ProjectSettings/TimeManager.asset in seconds.</summary>
        private const float MaximumDelta = 1 / 3f;

        /// <summary>Limits the duration of a stalled frame like Unity's Time.deltaTime. MajTimeline stays unlimited in both hosts.</summary>
        /// <param name="delta">Elapsed seconds since the last rendered frame.</param>
        /// <returns>The seconds by which source animations advance.</returns>
        internal static float LimitDelta(double delta)
        {
            return Mathf.Min((float)delta, MaximumDelta);
        }

        /// <summary>Awaits the next input and scene update.</summary>
        /// <returns>A wait tied to the current application lifetime.</returns>
        internal static Task Yield()
        {
            return PlayerSession.Instance.NextFrameAsync(MajEnv.GlobalCT);
        }

        /// <summary>Awaits the next input and scene update within the lifetime of a source component.</summary>
        /// <param name="cancellationToken">Cancellation from the active scene.</param>
        /// <returns>The pending main-thread continuation.</returns>
        internal static Task Yield(CancellationToken cancellationToken)
        {
            return PlayerSession.Instance.NextFrameAsync(cancellationToken);
        }

        /// <summary>Awaits a number of scene updates within the lifetime of a source component.</summary>
        /// <param name="delayFrameCount">Updates counted by the source controller.</param>
        /// <param name="cancellationToken">Cancellation from the active scene.</param>
        /// <returns>The pending main-thread continuation.</returns>
        internal static async Task DelayFrame(int delayFrameCount, CancellationToken cancellationToken)
        {
            for (var i = 0; i < delayFrameCount; i++)
            {
                await Yield(cancellationToken);
            }
        }

        /// <summary>Applies a source delay owned by an explicit transition lifetime.</summary>
        /// <param name="milliseconds">Delay from the source controller.</param>
        /// <param name="cancellationToken">Cancellation from the active player.</param>
        /// <returns>The pending main-thread continuation.</returns>
        internal static Task Delay(int milliseconds, CancellationToken cancellationToken)
        {
            return Task.Delay(milliseconds, cancellationToken);
        }

        /// <summary>Waits for the controller's transition delay.</summary>
        /// <param name="milliseconds">The original delay in milliseconds.</param>
        /// <returns>A cancellable wait which resumes on the Godot thread.</returns>
        internal static Task Delay(int milliseconds)
        {
            return Task.Delay(milliseconds, MajEnv.GlobalCT);
        }
    }
}
