#nullable enable
#if GODOT_ANDROID
using Godot;
using System;
using System.Runtime.InteropServices;

namespace MajdataPlay.GodotPlayer.Platform.Android
{
    /// <summary>Maps the display properties read by the original Android buffer controller to Godot.</summary>
    internal sealed class AndroidDisplay
    {
        /// <summary>Gets the main output of the active Godot activity.</summary>
        internal static AndroidDisplay main { get; } = new();

        /// <summary>Reads the actual SurfaceView layout independent of the current Android buffer.</summary>
        /// <returns>The paired width and height last published by the UI thread, or zero before resizing.</returns>
        [DllImport("majdata_android", CallingConvention = CallingConvention.Cdecl, EntryPoint = "majdata_android_layout_size")]
        private static extern ulong LayoutSize();

        /// <summary>Gets the logical size of the Android view used to place buttons and route touch.</summary>
        internal static Vector2I ViewSize { get; private set; }

        /// <summary>Refreshes the physical view size before the source controller processes this frame.</summary>
        internal static void Sample()
        {
            var size = LayoutSize();
            ViewSize = size == 0
                ? PlayerSession.Instance.GetWindow().Size
                : new Vector2I((int)(size >> 32), (int)(uint)size);
        }

        /// <summary>Gets the current window orientation width.</summary>
        internal static int width => ViewSize.X;

        /// <summary>Gets the current window orientation height.</summary>
        internal static int height => ViewSize.Y;

        /// <summary>Gets the actual width of the host view before surface scaling.</summary>
        internal int systemWidth => width;

        /// <summary>Gets the actual height of the host view before surface scaling.</summary>
        internal int systemHeight => height;

        /// <summary>Gets the width of the buffer reported by Android, including fixed-size requests.</summary>
        internal int renderingWidth => PlayerSession.Instance.GetWindow().Size.X;

        /// <summary>Gets the height of the buffer reported by Android, including fixed-size requests.</summary>
        internal int renderingHeight => PlayerSession.Instance.GetWindow().Size.Y;

        /// <summary>Asks the host activity to apply the original policy's selected size on its UI thread.</summary>
        /// <param name="requestedWidth">Native surface width in pixels.</param>
        /// <param name="requestedHeight">Native surface height in pixels.</param>
        /// <param name="reduced">Whether to fix the surface size or restore its layout.</param>
        /// <exception cref="InvalidOperationException">The Godot activity was not available.</exception>
        internal void SetRenderingResolution(int requestedWidth, int requestedHeight, bool reduced)
        {
            var host = JavaClassWrapper.Wrap("net.majdata.majdataplay.GodotActivityEvents");
            if (host == null)
            {
                throw new InvalidOperationException("Android surface integration is unavailable.");
            }
            host.Call("requestSize", requestedWidth, requestedHeight, reduced);
            if (JavaClassWrapper.GetException() != null)
            {
                throw new InvalidOperationException("Android could not schedule a surface size change.");
            }
        }
    }
}
#endif
