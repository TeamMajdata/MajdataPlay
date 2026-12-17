#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Owns the input actions of a scene or a focused view.</summary>
    internal interface IUiInputHandler
    {
        /// <summary>Handles input synchronously while the publication is valid.</summary>
        /// <param name="context">Shared state for one dispatch, including actions taken by earlier handlers.</param>
        void HandleInput(ref UiInputContext context);

        /// <summary>Cancels pending actions, holds and repeats when input ownership changes.</summary>
        void CancelInput();
    }
}
