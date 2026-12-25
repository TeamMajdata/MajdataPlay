using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>
    /// Tracks how long a control has been held without allocating. Multiple thresholds can share one duration, and
    /// callers choose whether the press frame contributes time and whether a threshold is strict or inclusive.
    /// </summary>
    internal struct UiHoldState
    {
        /// <summary>The accumulated hold time in seconds.</summary>
        private float _heldDuration;

        /// <summary>Gets the accumulated hold time in seconds.</summary>
        internal float HeldDuration => _heldDuration;

        /// <summary>Gets whether a hold is currently armed.</summary>
        internal bool IsHeld => _isHeld;

        /// <summary>Whether the current hold has accumulated time.</summary>
        private bool _isHeld;

        /// <summary>Starts a new hold with a zero duration.</summary>
        internal void Begin()
        {
            _isHeld = true;
            _heldDuration = 0f;
        }

        /// <summary>Advances a held control, starting the hold when the control is pressed.</summary>
        /// <param name="isPressed">Whether the control is held.</param>
        /// <param name="deltaTime">The frame duration; non-finite or non-positive values do not advance the timer.</param>
        /// <returns>The held duration after the update, or zero when the control is not held.</returns>
        internal float Advance(bool isPressed, float deltaTime)
        {
            if (!isPressed)
            {
                Cancel();
                return 0f;
            }
            _isHeld = true;
            if (float.IsFinite(deltaTime) && deltaTime > 0f)
            {
                _heldDuration += deltaTime;
            }
            return _heldDuration;
        }

        /// <summary>Gets whether the accumulated duration is strictly greater than a threshold.</summary>
        /// <param name="threshold">The threshold in seconds.</param>
        /// <returns>Whether the duration is greater than the threshold.</returns>
        internal bool IsGreaterThan(float threshold)
        {
            return _isHeld && _heldDuration > threshold;
        }

        /// <summary>Gets whether the accumulated duration has reached a threshold.</summary>
        /// <param name="threshold">The threshold in seconds.</param>
        /// <returns>Whether the duration is greater than or equal to the threshold.</returns>
        internal bool IsAtLeast(float threshold)
        {
            return _isHeld && _heldDuration >= threshold;
        }

        /// <summary>Gets a zero-to-one progress value for a threshold.</summary>
        /// <param name="threshold">The threshold in seconds; non-positive values report no progress.</param>
        /// <returns>The clamped progress.</returns>
        internal float GetProgress(float threshold)
        {
            if (!_isHeld || threshold <= 0f || !float.IsFinite(threshold))
            {
                return 0f;
            }
            return Math.Clamp(_heldDuration / threshold, 0f, 1f);
        }

        /// <summary>Resets the timer and the held flag.</summary>
        internal void Cancel()
        {
            _isHeld = false;
            _heldDuration = 0f;
        }
    }
}
