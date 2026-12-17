using System.Runtime.CompilerServices;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>
    /// A frame snapshot for a physical button or touch sensor.
    /// Updated once by <see cref="InputManager"/> after raw input has been sampled.
    /// </summary>
    internal struct InputControlState
    {
        /// <summary>Delay between releasing a menu control and confirming its duration.</summary>
        private const float ReleaseDelaySeconds = 0.1f;

        /// <summary>Accumulated duration of the active hold.</summary>
        private float _heldDuration;
        /// <summary>Duration of the hold awaiting a delayed release.</summary>
        private float _pendingReleaseHeldDuration;
        /// <summary>Tracks the first click in the current confirmation window.</summary>
        private UiClickDelay _clickDelay;
        /// <summary>Seconds until the pending release is ready.</summary>
        private float _releaseCompletionDelay;
        /// <summary>Press that owns the pending release.</summary>
        private uint _releaseOwnerPressVersion;
        /// <summary>Whether a release is waiting for the delay.</summary>
        private bool _isReleasePending;
        /// <summary>Whether to publish the release on the next update.</summary>
        private bool _completeReleaseNextFrame;
        /// <summary>Whether an old scene owns the current hold.</summary>
        private bool _suppressUntilRelease;

        /// <summary>Gets whether the control is held.</summary>
        public bool IsPressed { get; private set; }
        /// <summary>Gets whether the control turned on.</summary>
        public bool PressedThisFrame { get; private set; }
        /// <summary>Gets whether the control turned off.</summary>
        public bool ReleasedThisFrame { get; private set; }
        /// <summary>Gets the unscaled time step used by independently cancelled UI actions.</summary>
        internal float Elapsed { get; private set; }

        /// <summary>Gets whether the first press completed its confirmation window.</summary>
        public bool ClickCompletedThisFrame { get; private set; }
        /// <summary>Gets whether the most recent release completed its delay.</summary>
        public bool ReleaseCompletedThisFrame { get; private set; }
        /// <summary>Gets the press version that owns the delayed click completed in this frame, or zero.</summary>
        public uint ClickCompletedPressVersion { get; private set; }
        /// <summary>Gets the press version that owns the delayed release completed in this frame, or zero.</summary>
        public uint ReleaseCompletedPressVersion { get; private set; }
        /// <summary>Gets the number of accepted press edges on this control, used to attribute delayed pulses.</summary>
        public uint PressVersion { get; private set; }
        /// <summary>Gets the held seconds associated with this frame's release completion.</summary>
        public float ReleaseHeldDuration { get; private set; }

        /// <summary>Advances edge detection and delayed notifications once for this input frame.</summary>
        /// <param name="isPressed">Whether the control is held.</param>
        /// <param name="pressedThisFrame">Whether a press began.</param>
        /// <param name="releasedThisFrame">Whether a hold ended.</param>
        /// <param name="deltaTime">The unscaled frame duration in seconds.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Update(bool isPressed, bool pressedThisFrame, bool releasedThisFrame, float deltaTime)
        {
            if (_suppressUntilRelease)
            {
                if (!isPressed)
                {
                    _suppressUntilRelease = false;
                }
                return;
            }

            ReleaseCompletedThisFrame = _completeReleaseNextFrame;
            ReleaseCompletedPressVersion = ReleaseCompletedThisFrame ? _releaseOwnerPressVersion : 0u;
            ReleaseHeldDuration = ReleaseCompletedThisFrame ? _pendingReleaseHeldDuration : 0f;
            _completeReleaseNextFrame = false;

            Elapsed = float.IsFinite(deltaTime) && deltaTime > 0f ? deltaTime : 0f;
            if (_isReleasePending)
            {
                _releaseCompletionDelay -= Elapsed;
                if (_releaseCompletionDelay <= 0f)
                {
                    _isReleasePending = false;
                    _completeReleaseNextFrame = true;
                }
            }
            if (pressedThisFrame)
            {
                PressVersion++;
                if (PressVersion == 0u)
                {
                    PressVersion = 1u;
                }
                _heldDuration = 0f;
                // A new hold supersedes any release that would otherwise end it.
                _isReleasePending = false;
                _completeReleaseNextFrame = false;
                ReleaseCompletedThisFrame = false;
                ReleaseCompletedPressVersion = 0;
                ReleaseHeldDuration = 0f;
            }
            ClickCompletedPressVersion = _clickDelay.Advance(Elapsed, pressedThisFrame ? PressVersion : 0u);
            ClickCompletedThisFrame = ClickCompletedPressVersion != 0;
            if (isPressed)
            {
                _heldDuration += Elapsed;
            }
            if (releasedThisFrame)
            {
                var releasedHeldDuration = _heldDuration;
                _heldDuration = 0f;
                if (!_isReleasePending && !_completeReleaseNextFrame && !ReleaseCompletedThisFrame)
                {
                    _pendingReleaseHeldDuration = releasedHeldDuration;
                    _releaseCompletionDelay = ReleaseDelaySeconds;
                    _isReleasePending = true;
                    _releaseOwnerPressVersion = PressVersion;
                }
            }

            IsPressed = isPressed;
            PressedThisFrame = pressedThisFrame;
            ReleasedThisFrame = releasedThisFrame;
        }

        /// <summary>Discards pending pulses and prevents a held control from entering the new scene.</summary>
        /// <param name="isCurrentlyPressed">Whether the physical control is still held.</param>
        internal void ResetForSceneChange(bool isCurrentlyPressed)
        {
            this = default;
            _suppressUntilRelease = isCurrentlyPressed;
        }
    }
}
