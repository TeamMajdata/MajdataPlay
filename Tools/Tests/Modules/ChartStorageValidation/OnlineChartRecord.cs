#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Tracks the server, catalog identity and content hash supplied to a remote song.</summary>
    /// <param name="Server">The endpoint key.</param>
    /// <param name="ChartId">The online selection identity.</param>
    /// <param name="ChartHash">The favorite and playlist identity.</param>
    internal sealed record OnlineChartRecord(string Server, string ChartId, string ChartHash);
}
