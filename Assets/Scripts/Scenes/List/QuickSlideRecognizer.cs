using MajdataPlay.IO;
using System;

#nullable enable
namespace MajdataPlay.Scenes.List
{
    /// <summary>Recognizes ordered song-list swipes from logical touch press edges, without a Unity clock.</summary>
    internal sealed class QuickSlideRecognizer
    {
        /// <summary>Maximum elapsed time between the first and last edges, inclusive.</summary>
        private static readonly TimeSpan s_window = TimeSpan.FromMilliseconds(300);

        /// <summary>Either sensor on the left of the center.</summary>
        private const ulong Left = (1UL << (int)SensorArea.B6) | (1UL << (int)SensorArea.B7);

        /// <summary>Either sensor on the right of the center.</summary>
        private const ulong Right = (1UL << (int)SensorArea.B2) | (1UL << (int)SensorArea.B3);

        /// <summary>The merged center sensor.</summary>
        private const ulong Center = 1UL << (int)SensorArea.C;

        /// <summary>
        /// Left swipes advance the list. Keep their priority for ambiguous simultaneous edges.
        /// The existing rightward layout has no three-step path starting at E7.
        /// </summary>
        private readonly Path[] _paths =
        {
            new(1, Center, Left, Bit(SensorArea.E7)),
            new(1, Right, Center, Left),
            new(1, Bit(SensorArea.E3), Right, Center),
            new(1, Bit(SensorArea.D3), Bit(SensorArea.E3), Right, Center),
            new(-1, Center, Right, Bit(SensorArea.E3)),
            new(-1, Left, Center, Right),
            new(-1, Bit(SensorArea.D7), Bit(SensorArea.E7), Left, Center)
        };

        /// <summary>Contacts owned by paths with at least two observed steps.</summary>
        private ulong _reserved;

        /// <summary>Advances all candidates and consumes at most one swipe per frame.</summary>
        /// <param name="pressed">Raw press mask in <see cref="SensorArea"/> order.</param>
        /// <param name="now">Unscaled input time.</param>
        /// <returns>One for a left swipe, minus one for a right swipe, or zero while unmatched.</returns>
        internal int Update(ulong pressed, TimeSpan now)
        {
            _reserved = 0;
            for (var i = 0; i < _paths.Length; i++)
            {
                ref var path = ref _paths[i];
                if (path.Advance(pressed, now))
                {
                    var direction = path.Direction;
                    var contacts = path.Contacts;
                    Reset();
                    _reserved = contacts;
                    return direction;
                }
                _reserved |= path.Contacts;
            }
            return 0;
        }

        /// <summary>Checks whether an in-progress swipe has claimed a particular contact.</summary>
        /// <param name="area">The logical touch area.</param>
        /// <returns>True when an independent hold on this area should be cancelled.</returns>
        internal bool IsReserved(SensorArea area)
        {
            return (_reserved & Bit(area)) != 0;
        }

        /// <summary>Forgets every candidate on a match, scene transition or loss of focus.</summary>
        internal void Reset()
        {
            _reserved = 0;
            for (var i = 0; i < _paths.Length; i++)
            {
                _paths[i].Reset();
            }
        }

        /// <summary>Maps one touch area into the all-sensor binding's local mask.</summary>
        /// <param name="area">The touch area.</param>
        /// <returns>The sensor bit.</returns>
        private static ulong Bit(SensorArea area)
        {
            return 1UL << (int)area;
        }

        /// <summary>One ordered candidate, with alternatives represented by the bits in each step.</summary>
        private struct Path
        {
            /// <summary>Accepted contacts for each step, allocated once with the recognizer.</summary>
            private readonly ulong[] _steps;

            /// <summary>Time of the initial press.</summary>
            private TimeSpan _started;

            /// <summary>Index of the next required step.</summary>
            private int _next;

            /// <summary>Actual contacts seen so far, excluding unpressed alternatives.</summary>
            private ulong _seen;

            /// <summary>Declares one ordered swipe.</summary>
            /// <param name="direction">Signed list direction.</param>
            /// <param name="steps">Masks of interchangeable contacts in travel order.</param>
            internal Path(int direction, params ulong[] steps)
            {
                this = default;
                Direction = direction;
                _steps = steps;
            }

            /// <summary>Gets the signed list direction.</summary>
            internal int Direction { get; }

            /// <summary>Gets the claimed contacts. A single press still allows ordinary holds.</summary>
            internal ulong Contacts => _next >= 2 ? _seen : 0;

            /// <summary>Accepts consecutive steps in the same frame, ignoring unrelated edges.</summary>
            /// <param name="pressed">New sensor contacts.</param>
            /// <param name="now">The current unscaled time.</param>
            /// <returns>True after every required step has been observed.</returns>
            internal bool Advance(ulong pressed, TimeSpan now)
            {
                if (_next != 0 && (now < _started || now - _started > s_window))
                {
                    Reset();
                }
                if (_next == 0)
                {
                    _started = now;
                }
                while (_next < _steps.Length)
                {
                    var matches = _steps[_next] & pressed;
                    if (matches == 0)
                    {
                        break;
                    }
                    _seen |= matches;
                    _next++;
                }
                return _next == _steps.Length;
            }

            /// <summary>Discards only the observed progress, preserving the path definition.</summary>
            internal void Reset()
            {
                _next = 0;
                _seen = 0;
            }
        }
    }
}
