#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Coalesces presses until the first confirmation is published one frame after its delay.</summary>
    internal struct UiClickDelay
    {
        /// <summary>Compatibility delay for menu confirmation, independent of the visual animation speed.</summary>
        private const float ConfirmationDelaySeconds = 0.2f;

        /// <summary>The accepted press, or zero when idle.</summary>
        private uint _owner;

        /// <summary>Last observed press in this window if the publisher advanced while sampling paused.</summary>
        private uint _latest;

        /// <summary>Time remaining before the completion frame.</summary>
        private float _remaining;

        /// <summary>Advances a pending click or starts a new confirmation window.</summary>
        /// <param name="elapsed">The validated unscaled time step, in seconds.</param>
        /// <param name="pressVersion">The new press identifier, or zero for no new press.</param>
        /// <param name="publishedVersion">A control completion that can settle its own window after a skipped frame.</param>
        /// <returns>The completed press identifier, or zero while idle or waiting.</returns>
        internal uint Advance(float elapsed, uint pressVersion, uint publishedVersion = 0)
        {
            if (pressVersion != 0)
            {
                _latest = pressVersion;
            }
            if (_owner == 0)
            {
                if (pressVersion == 0 || pressVersion == publishedVersion)
                {
                    return pressVersion;
                }
                _owner = pressVersion;
                _remaining = ConfirmationDelaySeconds;
                return 0;
            }
            if (_owner != publishedVersion && _latest != publishedVersion && _remaining > 0f)
            {
                _remaining -= elapsed;
                return 0;
            }

            var completed = _owner;
            _owner = 0;
            return completed;
        }
    }
}
