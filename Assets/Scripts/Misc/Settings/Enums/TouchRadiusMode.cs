using UnityEngine.Scripting;

#nullable enable
namespace MajdataPlay.Settings
{
    /// <summary>Selects the radius to compare with each pointer's base radius.</summary>
    [Preserve]
    public enum TouchRadiusMode
    {
        /// <summary>Skip contact collection and drawing.</summary>
        Off,
        /// <summary>Show only the adjusted base radius and routing result.</summary>
        Base,
        /// <summary>Compare the sampled radius for group A.</summary>
        A,
        /// <summary>Compare the sampled radius for group B.</summary>
        B,
        /// <summary>Compare the sampled radius for group C.</summary>
        C,
        /// <summary>Compare the sampled radius for group D.</summary>
        D,
        /// <summary>Compare the sampled radius for group E.</summary>
        E,
    }
}
