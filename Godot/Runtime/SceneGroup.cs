#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Maps a source CanvasGroup's alpha to modulation of a converted control and its children.</summary>
    internal sealed class SceneGroup
    {
        /// <summary>Godot node holding the group inherited from Unity.</summary>
        internal Control Root { get; }

        /// <summary>Binds the existing parent without changing its geometry.</summary>
        /// <param name="root">Control exported from the CanvasGroup object.</param>
        internal SceneGroup(Control root)
        {
            Root = root;
        }

        /// <summary>Gets the active state including the source indicator's parent.</summary>
        internal bool isActiveAndEnabled => Root.IsVisibleInTree() && Root.ProcessMode != Node.ProcessModeEnum.Disabled;

        /// <summary>Gets or sets group alpha while retaining the parent RGB channels.</summary>
        internal float alpha
        {
            get => Root.Modulate.A;
            set => Root.Modulate = new Color(Root.Modulate, value);
        }
    }
}
