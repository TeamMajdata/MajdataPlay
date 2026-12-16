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
        float _heldDuration;
        float _pendingReleaseHeldDuration;
        float _clickCompletionDelay;
        float _releaseCompletionDelay;
        uint _clickOwnerPressVersion;
        uint _releaseOwnerPressVersion;
        bool _isClickPending;
        bool _isReleasePending;
        bool _completeClickNextFrame;
        bool _completeReleaseNextFrame;
        bool _suppressUntilRelease;

        public bool IsPressed { get; private set; }
        public bool PressedThisFrame { get; private set; }
        public bool ReleasedThisFrame { get; private set; }
        public bool ClickCompletedThisFrame { get; private set; }
        public bool ReleaseCompletedThisFrame { get; private set; }
        /// <summary>Gets the press version that owns the delayed click completed in this frame, or zero.</summary>
        public uint ClickCompletedPressVersion { get; private set; }
        /// <summary>Gets the press version that owns the delayed release completed in this frame, or zero.</summary>
        public uint ReleaseCompletedPressVersion { get; private set; }
        /// <summary>Gets the number of accepted press edges on this control, used to attribute delayed pulses.</summary>
        public uint PressVersion { get; private set; }
        public float ReleaseHeldDuration { get; private set; }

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

            ClickCompletedThisFrame = _completeClickNextFrame;
            ClickCompletedPressVersion = ClickCompletedThisFrame ? _clickOwnerPressVersion : 0u;
            ReleaseCompletedThisFrame = _completeReleaseNextFrame;
            ReleaseCompletedPressVersion = ReleaseCompletedThisFrame ? _releaseOwnerPressVersion : 0u;
            ReleaseHeldDuration = ReleaseCompletedThisFrame ? _pendingReleaseHeldDuration : 0f;
            _completeClickNextFrame = false;
            _completeReleaseNextFrame = false;

            var elapsed = float.IsFinite(deltaTime) && deltaTime > 0f ? deltaTime : 0f;
            if (_isClickPending)
            {
                _clickCompletionDelay -= elapsed;
                if (_clickCompletionDelay <= 0f)
                {
                    _isClickPending = false;
                    _completeClickNextFrame = true;
                }
            }
            if (_isReleasePending)
            {
                _releaseCompletionDelay -= elapsed;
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
                if (!_isClickPending && !_completeClickNextFrame && !ClickCompletedThisFrame)
                {
                    _clickCompletionDelay = InputManager.UI_CLICK_ANIMATION_DURATION_SEC * 2f;
                    _isClickPending = true;
                    _clickOwnerPressVersion = PressVersion;
                }
            }
            if (isPressed)
            {
                _heldDuration += elapsed;
            }
            if (releasedThisFrame)
            {
                var releasedHeldDuration = _heldDuration;
                _heldDuration = 0f;
                if (!_isReleasePending && !_completeReleaseNextFrame && !ReleaseCompletedThisFrame)
                {
                    _pendingReleaseHeldDuration = releasedHeldDuration;
                    _releaseCompletionDelay = InputManager.UI_CLICK_ANIMATION_DURATION_SEC;
                    _isReleasePending = true;
                    _releaseOwnerPressVersion = PressVersion;
                }
            }

            IsPressed = isPressed;
            PressedThisFrame = pressedThisFrame;
            ReleasedThisFrame = releasedThisFrame;
        }

        internal void ResetForSceneChange(bool isCurrentlyPressed)
        {
            this = default;
            _suppressUntilRelease = isCurrentlyPressed;
        }
    }
}
