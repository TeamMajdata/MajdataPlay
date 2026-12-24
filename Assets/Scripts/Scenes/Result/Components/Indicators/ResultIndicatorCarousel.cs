using System;
using UnityEngine;
using UnityEngine.Serialization;

#nullable enable
namespace MajdataPlay.Scenes.Result.Components.Indicators
{
    /// <summary>Shares one result status line among active indicators without hiding their controls.</summary>
    public sealed class ResultIndicatorCarousel : MonoBehaviour
    {
        /// <summary>Seconds to keep a status fully visible before showing the next one.</summary>
        private const float HoldDuration = 2.5f;

        /// <summary>Seconds for each half of the transition between statuses.</summary>
        private const float FadeDuration = 0.75f;

        /// <summary>Independent opacity groups in display order. Inactive indicators have no status to show.</summary>
        [SerializeField]
        [FormerlySerializedAs("Indicators")]
        private CanvasGroup[] _indicators = Array.Empty<CanvasGroup>();

        /// <summary>Index of the status being displayed, or -1 while all statuses are inactive.</summary>
        private int _currentIndex = -1;

        /// <summary>Urgent status to show after the outgoing fade, or -1 for normal rotation.</summary>
        private int _requestedIndex = -1;

        /// <summary>Time spent at full opacity since selecting the current status.</summary>
        private float _heldSeconds;

        /// <summary>Linear fade progress before easing the displayed opacity.</summary>
        private float _visibility;

        private void OnEnable()
        {
            _currentIndex = -1;
            _requestedIndex = -1;
            foreach (var group in _indicators)
            {
                if (group != null)
                {
                    group.alpha = 0f;
                }
            }
        }

        private void LateUpdate()
        {
            Advance(Time.unscaledDeltaTime);
        }

        /// <summary>Starts a turn for an urgent notice, preserving both fades if another status is visible.</summary>
        /// <param name="indicator">The active status that needs to be read before confirmation becomes available.</param>
        internal void RequestTurn(CanvasGroup indicator)
        {
            var index = Array.IndexOf(_indicators, indicator);
            if (index < 0 || !indicator.isActiveAndEnabled)
            {
                return;
            }

            if (index == _currentIndex)
            {
                // A new notice on the outgoing status reverses its fade and gets a full hold.
                _requestedIndex = -1;
                _heldSeconds = 0f;
                return;
            }
            _requestedIndex = index;
            _heldSeconds = HoldDuration;
        }

        /// <summary>Fades out the current status completely before fading in the next available one.</summary>
        /// <param name="deltaTime">Unscaled seconds since the last frame.</param>
        internal void Advance(float deltaTime)
        {
            var current = _currentIndex < 0 ? null : _indicators[_currentIndex];
            if (current == null || !current.isActiveAndEnabled)
            {
                if (current != null)
                {
                    current.alpha = 0f;
                }
                BeginTurn(FindNextIndex(), visible: true);
                return;
            }

            if (_visibility == 1f && _heldSeconds < HoldDuration)
            {
                _heldSeconds += deltaTime;
                if (_heldSeconds < HoldDuration)
                {
                    return;
                }
                deltaTime = _heldSeconds - HoldDuration;
            }

            var nextIndex = _heldSeconds >= HoldDuration ? FindNextIndex() : _currentIndex;
            var fadeOut = nextIndex != _currentIndex;
            if (!fadeOut && _visibility == 1f)
            {
                return;
            }

            var target = fadeOut ? 0f : 1f;
            _visibility = Mathf.MoveTowards(_visibility, target, deltaTime / FadeDuration);
            current.alpha = Mathf.SmoothStep(0f, 1f, _visibility);
            if (fadeOut && _visibility == 0f)
            {
                BeginTurn(nextIndex, visible: false);
            }
        }

        /// <summary>Selects a status and resumes normal rotation from its position.</summary>
        /// <param name="index">The selected status, or -1 for an empty line.</param>
        /// <param name="visible">Whether the line was empty and can be filled immediately.</param>
        private void BeginTurn(int index, bool visible)
        {
            _currentIndex = index;
            _requestedIndex = -1;
            _heldSeconds = 0f;
            _visibility = visible ? 1f : 0f;
            if (index >= 0)
            {
                _indicators[index].alpha = _visibility;
            }
        }

        /// <summary>Searches forward once, wrapping around to the current indicator if it is the only one.</summary>
        /// <returns>The next active index, or -1 when no indicator is available.</returns>
        private int FindNextIndex()
        {
            if (_requestedIndex >= 0)
            {
                var requested = _indicators[_requestedIndex];
                if (requested != null && requested.isActiveAndEnabled)
                {
                    return _requestedIndex;
                }
                _requestedIndex = -1;
            }
            for (var offset = 1; offset <= _indicators.Length; offset++)
            {
                var index = (_currentIndex + offset) % _indicators.Length;
                var group = _indicators[index];
                if (group != null && group.isActiveAndEnabled)
                {
                    return index;
                }
            }
            return -1;
        }
    }
}
