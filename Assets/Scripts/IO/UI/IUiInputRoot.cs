#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Identifies the single input entry point of an active menu scene.</summary>
    internal interface IUiInputRoot : IUiInputHandler
    {
        /// <summary>Gets the logical scene for which this manager accepts input.</summary>
        MajScenes InputScene { get; }
    }
}
