#nullable enable
using Godot;
using MajdataPlay.Scenes.Game;
using MajSimai;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Displays the source Skia analyzer output in the original RawImage rectangle.</summary>
    internal static class ChartDisplay
    {
        /// <summary>Removes the editor's sample series while preserving the range highlight and graph.</summary>
        /// <param name="container">The exported component with serialized XCharts preview objects.</param>
        internal static void HidePreview(Node container)
        {
            foreach (var child in container.GetChildren())
            {
                if (child is Control control && child.Name != "Graph" && child.Name != "Image")
                {
                    control.Hide();
                }
            }
        }

        /// <summary>Renders the chart with the original analyzer, dimensions and time range.</summary>
        /// <param name="graph">Converted RawImage component.</param>
        /// <param name="chart">Parsed chart used by the current source controller.</param>
        /// <param name="offset">Audio alignment offset in seconds.</param>
        /// <param name="length">Track length requested by the source UI, if known.</param>
        internal static void Bind(TextureRect graph, SimaiChart chart, float offset, float? length)
        {
            var source = new ChartVisualDisplayer(graph);
            source.SetSimaiChart(chart, offset, length);
            source.LateUpdate();
        }
    }
}
