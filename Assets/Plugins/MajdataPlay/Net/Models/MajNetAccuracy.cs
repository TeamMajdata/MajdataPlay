using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using UnityEngine.Scripting;

#nullable enable
namespace MajdataPlay.Net.Models
{
    /// <summary>The two achievement percentages stored in the <c>acc</c> field of an account or submitted score.</summary>
    [Preserve]
    [JsonObject(NamingStrategyType = typeof(CamelCaseNamingStrategy))]
    public readonly struct MajNetAccuracy
    {
        /// <summary>Gets the DX achievement percentage.</summary>
        [Preserve]
        public double DX { get; init; }

        /// <summary>Gets the classic achievement percentage.</summary>
        [Preserve]
        public double Classic { get; init; }
    }
}
