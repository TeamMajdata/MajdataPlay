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

        /// <summary>Time spent at full opacity since selecting the current status.</summary>
        private float _heldSeconds;

        /// <summary>Linear fade progress before easing the displayed opacity.</summary>
        private float _visibility;

        private void OnEnable()
        {
            _currentIndex = -1;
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
                _currentIndex = FindNextIndex();
                if (_currentIndex >= 0)
                {
                    _heldSeconds = 0f;
                    _visibility = 1f;
                    _indicators[_currentIndex].alpha = 1f;
                }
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
                _currentIndex = nextIndex;
                _heldSeconds = 0f;
            }
        }

        /// <summary>Searches forward once, wrapping around to the current indicator if it is the only one.</summary>
        /// <returns>The next active index, or -1 when no indicator is available.</returns>
        private int FindNextIndex()
        {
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
