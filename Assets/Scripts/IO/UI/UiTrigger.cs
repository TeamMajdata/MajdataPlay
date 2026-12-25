#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Selects which signal of a logical action a handler wants to claim.</summary>
    internal enum UiTrigger : byte
    {
        /// <summary>A new press edge.</summary>
        Pressed,
        /// <summary>One or more controls remain down.</summary>
        Held,
        /// <summary>A release edge.</summary>
        Released,
        /// <summary>A delayed confirmation.</summary>
        ClickCompleted,
        /// <summary>A delayed release with a held duration.</summary>
        ReleaseCompleted
    }
}
