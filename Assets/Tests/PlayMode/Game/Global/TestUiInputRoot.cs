using MajdataPlay.IO;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Tests.Game.Global.PlayMode
{
    /// <summary>Tracks registration, cancellation and reentrant dispatch without a real menu.</summary>
    internal sealed class TestUiInputRoot : MonoBehaviour, IUiInputRoot
    {
        /// <inheritdoc/>
        public MajScenes InputScene { get; set; } = MajScenes.List;

        /// <summary>Gets the number of publications delivered.</summary>
        internal int Deliveries { get; private set; }

        /// <summary>Gets the number of focus losses.</summary>
        internal int Cancellations { get; private set; }

        private void OnEnable()
        {
            UiInputRouter.Register(this);
        }

        private void OnDisable()
        {
            UiInputRouter.Unregister(this);
        }

        /// <inheritdoc/>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            Deliveries++;
            if (Deliveries == 1)
            {
                UiInputRouter.Dispatch(context.Frame);
            }
        }

        /// <inheritdoc/>
        void IUiInputHandler.CancelInput()
        {
            Cancellations++;
        }
    }
}
