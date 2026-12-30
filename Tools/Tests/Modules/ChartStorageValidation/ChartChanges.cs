#nullable enable
using System;

namespace MajdataNet.Client.Models
{
    /// <summary>Exposes the incremental response fields inspected by the storage caller.</summary>
    internal sealed class ChartChanges
    {
        /// <summary>Gets the end of the synchronization interval.</summary>
        public DateTimeOffset To { get; init; }
        /// <summary>Gets whether this interval covers all changes.</summary>
        public bool IsComplete { get; init; }
        /// <summary>Gets the changes to chart identities.</summary>
        public (ChartChangeKind Kind, Guid ChartId)[] Changes { get; init; } = [];
    }
}
