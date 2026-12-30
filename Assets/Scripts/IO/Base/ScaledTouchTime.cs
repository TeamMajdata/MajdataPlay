#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Corrects the touch times of the Tuanjie engine on OpenHarmony.</summary>
    /// <remarks>
    /// The input system expects events in seconds of the monotonic system clock and subtracts the start time of the game from
    /// them. The engine passes milliseconds, so every touch seems to come from the distant future and the judgment ignores it.
    /// </remarks>
    internal static class ScaledTouchTime
    {
        /// <summary>The factor between the unit that the engine passes and seconds.</summary>
        private const double Scale = 1000;

        /// <summary>Converts an event time in milliseconds into the time that the input system should have reported.</summary>
        /// <param name="eventSeconds">The reported event time.</param>
        /// <param name="runtimeSeconds">The current input-system runtime time in seconds.</param>
        /// <param name="monotonicSeconds">The monotonic system time in seconds, taken at the same moment.</param>
        /// <returns>
        /// The corrected time in runtime seconds. A time that is not in the future is returned as it is, because an engine
        /// that passes seconds needs no correction.
        /// </returns>
        internal static double Correct(double eventSeconds, double runtimeSeconds, double monotonicSeconds)
        {
            if (eventSeconds <= runtimeSeconds)
            {
                return eventSeconds;
            }
            var startSeconds = monotonicSeconds - runtimeSeconds;
            return ((eventSeconds + startSeconds) / Scale) - startSeconds;
        }
    }
}
