#nullable enable
using System;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Bounded exponential backoff for one group of Android controller bridge calls. A failing group waits before its
    /// next attempt without disabling any other group. The class has no Unity dependency so that tests can run it
    /// directly.
    /// </summary>
    internal sealed class AndroidControllerRetry
    {
        /// <summary>The delay after the first failure, in seconds.</summary>
        private readonly float _firstDelay;
        /// <summary>The longest delay between attempts, in seconds.</summary>
        private readonly float _maxDelay;
        /// <summary>The time from which the next attempt may run.</summary>
        private float _retryAt;

        /// <summary>Creates a backoff that starts ready.</summary>
        /// <param name="firstDelay">The delay after the first failure, in seconds.</param>
        /// <param name="maxDelay">The longest delay between attempts, in seconds.</param>
        /// <exception cref="ArgumentOutOfRangeException">A delay is not positive, or the first delay exceeds the longest one.</exception>
        public AndroidControllerRetry(float firstDelay, float maxDelay)
        {
            if (firstDelay <= 0 || maxDelay < firstDelay)
            {
                throw new ArgumentOutOfRangeException(nameof(firstDelay), "Delays must be positive and ordered.");
            }
            _firstDelay = firstDelay;
            _maxDelay = maxDelay;
        }

        /// <summary>Gets the number of consecutive failures since the last success.</summary>
        public int Failures { get; private set; }

        /// <summary>Returns whether the next attempt may run.</summary>
        /// <param name="now">The current time, in seconds.</param>
        /// <returns>True without earlier failures, or once the retry delay has passed.</returns>
        public bool IsReady(float now)
        {
            return Failures == 0 || now >= _retryAt;
        }

        /// <summary>Records a failed attempt and schedules the next one, doubling the delay up to its bound.</summary>
        /// <param name="now">The current time, in seconds.</param>
        /// <returns>The delay before the next attempt, in seconds.</returns>
        public float Fail(float now)
        {
            Failures++;
            var delay = Math.Min(_maxDelay, _firstDelay * (float)Math.Pow(2, Math.Min(Failures - 1, 16)));
            _retryAt = now + delay;
            return delay;
        }

        /// <summary>Records a successful attempt and clears the backoff.</summary>
        /// <returns>True when earlier attempts had failed, so the call group recovered.</returns>
        public bool Succeed()
        {
            var recovered = Failures > 0;
            Failures = 0;
            _retryAt = 0;
            return recovered;
        }
    }
}
