#nullable enable
using MajdataPlay;

namespace MajdataNet.Client.Models
{
    /// <summary>Exposes the metadata used to match a chart info response to a list.</summary>
    internal sealed class ChartInfo
    {
        /// <summary>Gets the chart identified by the response.</summary>
        public required ChartFixture Metadata { get; init; }
    }
}
