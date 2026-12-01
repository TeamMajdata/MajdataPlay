#nullable enable
using MajdataPlay.IO.AndroidController;
using UnityEngine.Scripting;

namespace MajdataPlay.Settings.OptionEnumerators
{
    /// <summary>
    /// Edits a boolean Android USB controller option and applies it once after a real edit. Reading, menu warm-up,
    /// language changes and pooled refreshes only initialize the enumerator and have no side effect.
    /// </summary>
    [Preserve]
    public sealed class AndroidControllerBooleanSettingEnumerator : DefaultBooleanEnumerator, IOptionEnumerator
    {
        /// <summary>Creates the enumerator for the setting UI.</summary>
        [Preserve]
        public AndroidControllerBooleanSettingEnumerator()
        {
        }

        /// <summary>Selects the next value and applies it when it changed.</summary>
        /// <returns>True when the value changed.</returns>
        public override bool MoveNext()
        {
            return Move(true);
        }

        /// <summary>Selects the previous value and applies it when it changed.</summary>
        /// <returns>True when the value changed.</returns>
        public override bool MovePrevious()
        {
            return Move(false);
        }

        /// <summary>Moves the selection and applies the Android USB controller settings after a successful change.</summary>
        /// <param name="moveNext">Whether to select the next value instead of the previous one.</param>
        /// <returns>True when the value changed.</returns>
        private bool Move(bool moveNext)
        {
            var previousValue = Value;
            var moved = moveNext ? base.MoveNext() : base.MovePrevious();
            if (!moved || Equals(previousValue, Value))
            {
                return false;
            }
            AndroidControllerRuntime.ApplySettings();
            return true;
        }
    }
}
