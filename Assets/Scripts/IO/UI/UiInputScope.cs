using System;
#if !GODOT
using UnityEngine;
#endif

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>One disposable registration in a scene input stack.</summary>
    internal sealed class UiInputScope : IDisposable
    {
        /// <summary>The owning stack, cleared on disposal.</summary>
        private UiInputStack? _stack;

        /// <summary>The view that receives this layer's input.</summary>
        private readonly IUiInputHandler _handler;

        /// <summary>Contacts owned through release and delayed pulses until their next fresh press.</summary>
        private ulong _captured;

        /// <summary>The input generation of the captured contacts.</summary>
        private uint _generation;

        /// <summary>Creates a registration for a specific layer.</summary>
        /// <param name="stack">The owning stack.</param>
        /// <param name="handler">The view to invoke.</param>
        /// <param name="modal">Whether to block lower views.</param>
        internal UiInputScope(UiInputStack stack, IUiInputHandler handler, bool modal)
        {
            _stack = stack;
            _handler = handler;
            IsModal = modal;
        }

        /// <summary>Gets whether this registration blocks all lower layers.</summary>
        internal bool IsModal { get; }

        /// <summary>Gets the physical sources owned by this layer through the current press cycle.</summary>
        internal ulong Captured => _captured;

        /// <summary>Processes this handler, protecting captured interactions from lower layers.</summary>
        /// <param name="context">The current scene dispatch.</param>
        internal void Dispatch(ref UiInputContext context)
        {
            if (_generation != context.Frame.Generation)
            {
                _generation = context.Frame.Generation;
                _captured = 0;
            }
            _captured &= ~context.Frame.PressedSources;
            var before = context.Consumed;
#if !GODOT
            if (_handler is not MonoBehaviour component || (component != null && component.isActiveAndEnabled))
#endif
            {
                _handler.HandleInput(ref context);
            }
            if (_stack != null)
            {
                _captured |= context.Consumed & ~before;
                context.BlockSources(_captured);
            }
        }

        /// <summary>Clears pending view interactions before a change of focus.</summary>
        internal void CancelInput()
        {
            _captured = 0;
#if !GODOT
            if (_handler is not MonoBehaviour component || component != null)
#endif
            {
                _handler.CancelInput();
            }
        }

        /// <summary>Unregisters exactly this layer. Repeated disposal has no effect.</summary>
        public void Dispose()
        {
            var stack = _stack;
            _stack = null;
            stack?.Remove(this);
        }
    }
}
