using UnityEngine.Scripting;

#nullable enable
namespace MajdataPlay.Settings
{
    /// <summary>Controls how much touch geometry the debug overlay displays.</summary>
    [Preserve]
    public enum TouchRadiusMode
    {
        /// <summary>Skip contact collection and drawing.</summary>
        Disable,

        /// <summary>Show the adjusted base radius and the final input target.</summary>
        Base,

        /// <summary>Also show the five sensor groups and their hit states.</summary>
        All
    }
}
