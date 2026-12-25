#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Plays the BGInfoHeader controller on the title of the center display.</summary>
    internal sealed class InfoHeaderAnimator
    {
        /// <summary>The converted title.</summary>
        private readonly Control _header;

        /// <summary>Times and horizontal scales of FadeInAnim.</summary>
        private readonly Vector2[] _fadeIn;

        /// <summary>Times and horizontal scales of FadeOutAnim.</summary>
        private readonly Vector2[] _fadeOut;

        /// <summary>The playing clip, or null in one of the idle states.</summary>
        private Vector2[]? _clip;

        /// <summary>Seconds since the start of the playing clip.</summary>
        private float _elapsed;

        /// <summary>Whether the last idle state shows the title.</summary>
        private bool _isShown;

        /// <summary>Whether the fadeIn trigger waits for the hidden state.</summary>
        private bool _isFadeInRequested;

        /// <summary>Whether the fadeOut trigger waits for the visible state.</summary>
        private bool _isFadeOutRequested;

        /// <summary>Starts in the Idle-off state, whose zero scale is part of the converted scene.</summary>
        /// <param name="header">The converted title.</param>
        /// <param name="scene">The game root holding the clip keys.</param>
        internal InfoHeaderAnimator(Control header, Node scene)
        {
            _header = header;
            _fadeIn = scene.GetMeta("infoHeaderFadeIn").AsVector2Array();
            _fadeOut = scene.GetMeta("infoHeaderFadeOut").AsVector2Array();
        }

        /// <summary>Sets the fadeIn trigger.</summary>
        internal void FadeIn()
        {
            _isFadeInRequested = true;
        }

        /// <summary>Sets the fadeOut trigger, which waits for a running fade-in to end.</summary>
        internal void FadeOut()
        {
            _isFadeOutRequested = true;
        }

        /// <summary>Advances the playing clip and consumes the triggers in the idle states.</summary>
        /// <param name="delta">Elapsed seconds since the last rendered frame.</param>
        internal void Update(double delta)
        {
            if (_clip != null)
            {
                _elapsed += SceneTiming.LimitDelta(delta);
                Apply(Sample(_clip, _elapsed));
                if (_elapsed < _clip[^1].X)
                {
                    return;
                }
                _isShown = _clip == _fadeIn;
                _clip = null;
            }
            if (!_isShown && _isFadeInRequested)
            {
                _isFadeInRequested = false;
                Play(_fadeIn);
            }
            else if (_isShown && _isFadeOutRequested)
            {
                _isFadeOutRequested = false;
                Play(_fadeOut);
            }
        }

        /// <summary>Starts a clip at its first key.</summary>
        /// <param name="clip">Keys of the clip.</param>
        private void Play(Vector2[] clip)
        {
            _clip = clip;
            _elapsed = 0;
            Apply(clip[0].Y);
        }

        /// <summary>Evaluates a curve whose tangents are flat at every key.</summary>
        /// <param name="keys">Times and values in ascending order.</param>
        /// <param name="time">Seconds since the first key.</param>
        /// <returns>The interpolated value, held after the last key.</returns>
        private static float Sample(Vector2[] keys, float time)
        {
            for (var i = 1; i < keys.Length; i++)
            {
                if (time < keys[i].X)
                {
                    var weight = Mathf.SmoothStep(keys[i - 1].X, keys[i].X, time);
                    return Mathf.Lerp(keys[i - 1].Y, keys[i].Y, weight);
                }
            }
            return keys[^1].Y;
        }

        /// <summary>Writes the animated scale.</summary>
        /// <param name="horizontal">Horizontal scale of the title.</param>
        private void Apply(float horizontal)
        {
            _header.Scale = new Vector2(horizontal, 1);
        }
    }
}
