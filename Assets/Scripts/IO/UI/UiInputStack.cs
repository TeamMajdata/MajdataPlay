using System.Collections.Generic;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Routes a scene's child views from the top overlay down to the first modal boundary.</summary>
    internal sealed class UiInputStack
    {
        /// <summary>Active layers in opening order. No collections are created during dispatch.</summary>
        private readonly List<UiInputScope> _layers = new(2);

        /// <summary>Detects focus changes during a handler, including a push immediately followed by a pop.</summary>
        private uint _revision;

        /// <summary>Prevents replay of a publication after a focus change.</summary>
        private UiFrameGate _gate;

        /// <summary>Contacts from closed overlays that must not release into the underlying view.</summary>
        private ulong _retired;

        /// <summary>Generation owning the retired contacts.</summary>
        private uint _generation;

        /// <summary>Pushes a view that receives exclusive input until its scope is disposed.</summary>
        /// <param name="handler">The modal view.</param>
        /// <returns>The ownership token. Dispose it to restore lower layers.</returns>
        internal UiInputScope PushModal(IUiInputHandler handler)
        {
            CancelInput();
            return Push(handler, true);
        }

        /// <summary>Pushes a view that lets unclaimed contacts reach underlying views.</summary>
        /// <param name="handler">The overlay.</param>
        /// <returns>The token that removes this registration.</returns>
        internal UiInputScope PushOverlay(IUiInputHandler handler)
        {
            return Push(handler, false);
        }

        /// <summary>Registers a view without inheriting a contact that opened it.</summary>
        /// <param name="handler">The view receiving input.</param>
        /// <param name="modal">Whether to block all lower layers.</param>
        /// <returns>A unique token for this registration.</returns>
        private UiInputScope Push(IUiInputHandler handler, bool modal)
        {
            var scope = new UiInputScope(this, handler, modal);
            handler.CancelInput();
            _layers.Add(scope);
            _gate.TryEnter(InputManager.CurrentUiFrame);
            _revision++;
            return scope;
        }

        /// <summary>Processes the stack once and stops on any change of focus or scene.</summary>
        /// <param name="context">Shared input claims for the active scene.</param>
        /// <returns>Whether the scene's ordinary actions may handle the remaining inputs.</returns>
        internal bool Dispatch(ref UiInputContext context)
        {
            if (!_gate.TryEnter(context.Frame))
            {
                return false;
            }
            if (context.Frame.Generation != _generation)
            {
                _generation = context.Frame.Generation;
                _retired = 0;
            }
            _retired &= ~context.Frame.PressedSources;
            context.BlockSources(_retired);
            var revision = _revision;
            for (var i = _layers.Count - 1; i >= 0; i--)
            {
                var layer = _layers[i];
                layer.Dispatch(ref context);
                if (revision != _revision)
                {
                    // The current handler may have disposed itself before its scope recorded the claim.
                    _retired |= context.Consumed;
                    return false;
                }
                if (!context.Frame.IsValid || layer.IsModal)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Cancels pending interactions without changing which views are visible.</summary>
        internal void CancelInput()
        {
            _revision++;
            for (var i = _layers.Count - 1; i >= 0; i--)
            {
                _layers[i].CancelInput();
            }
        }

        /// <summary>Removes one registration by identity and cancels any contacts held while covered.</summary>
        /// <param name="scope">The scope being disposed.</param>
        internal void Remove(UiInputScope scope)
        {
            var index = _layers.IndexOf(scope);
            if (index < 0)
            {
                return;
            }
            _layers.RemoveAt(index);
            _gate.TryEnter(InputManager.CurrentUiFrame);
            _revision++;
            _retired |= scope.Captured;
            scope.CancelInput();
            if (scope.IsModal)
            {
                for (var i = index - 1; i >= 0; i--)
                {
                    _layers[i].CancelInput();
                }
            }
        }
    }
}
