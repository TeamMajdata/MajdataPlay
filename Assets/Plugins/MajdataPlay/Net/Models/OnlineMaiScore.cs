using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using UnityEngine.Scripting;

#nullable enable
namespace MajdataPlay.Net.Models
{
    /// <summary>The body and routing information of a score submitted to <c>POST maiscore/level/{levelHash}</c>.</summary>
    [Preserve]
    [JsonObject(MemberSerialization.OptIn, NamingStrategyType = typeof(CamelCaseNamingStrategy))]
    public sealed class OnlineMaiScore
    {
        /// <summary>Gets the identifier of the chart the player played, on which the play is counted.</summary>
        [JsonProperty]
        public string ChartId { get; init; } = string.Empty;
        /// <summary>Gets the accuracies of this play.</summary>
        [JsonProperty]
        public MajNetAccuracy Acc { get; init; }
        /// <summary>Gets the DX score of this play.</summary>
        [JsonProperty]
        public long DXScore { get; init; }
        /// <summary>Gets the combo state of this play.</summary>
        [JsonProperty]
        public MajNetComboState ComboState { get; init; }
        /// <summary>Gets the level hash used in the submission route; null when the level hash is unavailable.</summary>
        [JsonIgnore]
        public string? LevelHash { get; init; }
        /// <summary>Gets the played difficulty, used only to submit to an older endpoint.</summary>
        [JsonIgnore]
        public MajNetChartLevel ChartLevel { get; init; }
    }
}
