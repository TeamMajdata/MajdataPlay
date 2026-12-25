using System.Collections.Generic;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Groups a view's bindings so every action participates in the same cancellation boundary.</summary>
    internal abstract class UiActionMap
    {
        /// <summary>Bindings in declaration order, populated once when the view is created.</summary>
        private readonly List<UiActionBinding> _bindings = new();

        /// <summary>Declares a standard action with independent physical edges.</summary>
        /// <param name="sources">Buttons or touch areas for the action.</param>
        /// <returns>The registered action.</returns>
        protected UiActionBinding Bind(params UiInputSource[] sources)
        {
            return Register(new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, sources));
        }

        /// <summary>Declares a single contact spanning multiple overlapping controls.</summary>
        /// <param name="sources">Controls sharing a single latch.</param>
        /// <returns>The registered action.</returns>
        protected UiActionBinding BindLatched(params UiInputSource[] sources)
        {
            return Register(new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.LatchedAny, sources));
        }

        /// <summary>Declares an action that observes physical statuses before scene suppression.</summary>
        /// <param name="sources">Controls used to interrupt gestures or track continuous holds.</param>
        /// <returns>The registered action.</returns>
        protected UiActionBinding BindRaw(params UiInputSource[] sources)
        {
            return Register(new UiActionBinding(UiActionSampling.RawState, UiActionAggregation.PerSource, sources));
        }

        /// <summary>Adds a binding with a specific layout, such as the complete sensor array.</summary>
        /// <param name="binding">The owned binding.</param>
        /// <returns>The registered binding.</returns>
        protected UiActionBinding Register(UiActionBinding binding)
        {
            _bindings.Add(binding);
            return binding;
        }

        /// <summary>Discards pending actions and suppresses contacts held at the current publication.</summary>
        internal void CancelAll()
        {
            CancelAll(InputManager.CurrentUiFrame);
        }

        /// <summary>Discards all pending actions at a specific focus boundary.</summary>
        /// <param name="frame">The publication whose contacts should be suppressed.</param>
        internal void CancelAll(in UiInputFrame frame)
        {
            foreach (var binding in _bindings)
            {
                binding.Cancel(frame);
            }
        }
    }
}
