using System.Runtime.CompilerServices;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>
    /// Small, callback-free helper for directional menu input with key repeat.
    /// </summary>
    internal struct InputRepeatState
    {
        const float MIN_INTERVAL = 0.001f;

        int _direction;
        float _heldDuration;
        float _nextRepeatAt;
        bool _suppressUntilRelease;

        public bool Update(
            bool positivePressed,
            bool negativePressed,
            float deltaTime,
            float delay,
            float interval,
            out int direction)
        {
            return Update(
                positivePressed,
                negativePressed,
                deltaTime,
                delay,
                interval,
                interval,
                out direction);
        }

        public bool Update(
            bool positivePressed,
            bool negativePressed,
            float deltaTime,
            float delay,
            float firstRepeatInterval,
            float repeatInterval,
            out int direction)
        {
            if (positivePressed)
            {
                direction = 1;
            }
            else if (negativePressed)
            {
                direction = -1;
            }
            else
            {
                direction = 0;
                Reset();
                return false;
            }
            if (_suppressUntilRelease)
            {
                return false;
            }
            if (direction != _direction)
            {
                if (_direction != 0)
                {
                    _direction = direction;
                    return false;
                }

                _direction = direction;
                _heldDuration = 0f;
                var initialInterval = firstRepeatInterval > MIN_INTERVAL ? firstRepeatInterval : MIN_INTERVAL;
                _nextRepeatAt = delay + initialInterval;
                return true;
            }

            if (float.IsFinite(deltaTime) && deltaTime > 0f)
            {
                _heldDuration += deltaTime;
            }
            if (_heldDuration < _nextRepeatAt)
            {
                return false;
            }

            _nextRepeatAt += repeatInterval > MIN_INTERVAL ? repeatInterval : MIN_INTERVAL;
            return true;
        }

        public void SuppressUntilRelease()
        {
            Reset();
            _suppressUntilRelease = true;
        }

        public void Reset()
        {
            _direction = 0;
            _heldDuration = 0f;
            _nextRepeatAt = 0f;
            _suppressUntilRelease = false;
        }
    }
}
