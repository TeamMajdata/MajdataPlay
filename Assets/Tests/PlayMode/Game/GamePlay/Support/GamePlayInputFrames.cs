using MajdataPlay.IO;

#nullable enable
namespace MajdataPlay.Tests.Game.GamePlay.PlayMode.Support
{
    /// <summary>Publishes isolated gameplay input with consistent raw masks and per-control edges.</summary>
    internal sealed class GamePlayInputFrames
    {
        /// <summary>Frame storage owned by a single test.</summary>
        private readonly UiInputFrame.Buffer _buffer = new();

        /// <summary>Persistent states for the simulated button ring.</summary>
        private readonly InputControlState[] _buttons = new InputControlState[UiInputSource.ButtonCount];

        /// <summary>Persistent states for the simulated touch panel.</summary>
        private readonly InputControlState[] _sensors = new InputControlState[UiInputSource.SensorCount];

        /// <summary>Monotonic timeline identifier of the current publication.</summary>
        private ulong _frame;

        /// <summary>Gets the contacts held at the last publication.</summary>
        internal ulong HeldSources { get; private set; }

        /// <summary>Gets or sets the generation used to simulate an input reset.</summary>
        internal uint Generation { get; set; } = 1;

        /// <summary>Advances the simulated controls and publishes the corresponding physical mask.</summary>
        /// <param name="held">All controls that are currently down.</param>
        /// <param name="elapsed">Unscaled frame duration in seconds.</param>
        /// <returns>A frame that is valid until the next call.</returns>
        internal UiInputFrame Publish(ulong held, float elapsed = 0.25f)
        {
            for (var i = 0; i < UiInputSource.SourceCount; i++)
            {
                var bit = 1UL << i;
                var before = (HeldSources & bit) != 0;
                var now = (held & bit) != 0;
                var states = i < _buttons.Length ? _buttons : _sensors;
                var index = i < _buttons.Length ? i : i - _buttons.Length;
                states[index].Update(now, now && !before, before && !now, elapsed);
            }
            var frame = _buffer.Publish(++_frame, Generation, _buttons, _sensors, HeldSources, held);
            HeldSources = held;
            return frame;
        }

        /// <summary>Combines the specified ring positions or P1 into a button mask.</summary>
        /// <param name="positions">One-based ring position digits and P for the sub-screen button.</param>
        /// <returns>The button mask in cabinet order.</returns>
        internal static ulong Buttons(string positions)
        {
            var mask = 0UL;
            foreach (var key in positions)
            {
                var button = key == 'P' ? ButtonZone.P1 : (ButtonZone)(key - '1');
                mask |= UiInputSource.From(button).Bit;
            }
            return mask;
        }

        /// <summary>Combines the specified outer touch positions.</summary>
        /// <param name="positions">One-based outer touch position digits.</param>
        /// <returns>The sensor mask in cabinet order.</returns>
        internal static ulong Sensors(string positions)
        {
            var mask = 0UL;
            foreach (var position in positions)
            {
                mask |= UiInputSource.From((SensorArea)(position - '1')).Bit;
            }
            return mask;
        }
    }
}
