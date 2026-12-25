#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer.Layout
{
    /// <summary>Adapts the source coordinate member names for ScreenPosCanvasLayout.</summary>
    internal static class CanvasCoordinates
    {
        extension(Vector2 point)
        {
            /// <summary>Horizontal coordinate in canvas units.</summary>
            internal float x => point.X;

            /// <summary>Vertical coordinate in canvas units.</summary>
            internal float y => point.Y;
        }

        extension(Vector4 edges)
        {
            /// <summary>Left edge in the original coordinate system.</summary>
            internal float x => edges.X;

            /// <summary>Top edge in the original coordinate system.</summary>
            internal float y => edges.Y;

            /// <summary>Right edge in the original coordinate system.</summary>
            internal float z => edges.Z;

            /// <summary>Bottom edge in the original coordinate system.</summary>
            internal float w => edges.W;
        }

        extension(Rect2 area)
        {
            /// <summary>Source mesh extents across both axes.</summary>
            internal Vector2 size => area.Size;

            /// <summary>Source mesh center before secondary display scaling.</summary>
            internal Vector2 center => area.GetCenter();

            /// <summary>Left edge of a source cover.</summary>
            internal float xMin => area.Position.X;

            /// <summary>Bottom edge of a source cover.</summary>
            internal float yMin => area.Position.Y;

            /// <summary>Horizontal extent of a source cover.</summary>
            internal float width => area.Size.X;

            /// <summary>Vertical extent of a source cover.</summary>
            internal float height => area.Size.Y;

            /// <summary>Creates a source rectangle from the four edges supplied by the layout.</summary>
            /// <param name="left">Lower horizontal coordinate.</param>
            /// <param name="bottom">Lower vertical coordinate.</param>
            /// <param name="right">Upper horizontal coordinate.</param>
            /// <param name="top">Upper vertical coordinate.</param>
            /// <returns>A rectangle in the original bottom-center coordinate system.</returns>
            internal static Rect2 MinMaxRect(float left, float bottom, float right, float top)
            {
                return new Rect2(left, bottom, right - left, top - bottom);
            }
        }
    }
}
