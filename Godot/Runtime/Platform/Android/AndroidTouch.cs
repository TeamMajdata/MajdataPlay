#nullable enable
#if GODOT_ANDROID
using System.Runtime.InteropServices;

namespace MajdataPlay.GodotPlayer.Platform.Android
{
    /// <summary>Reads the contact sizes published by the host activity.</summary>
    internal static class AndroidTouch
    {
        /// <summary>Gets the size of the latest MotionEvent for one pointer.</summary>
        /// <param name="pointer">Android pointer ID, which Godot also uses as the finger index.</param>
        /// <returns>The contact radius in view pixels, or zero for an unknown pointer.</returns>
        [DllImport("majdata_android", CallingConvention = CallingConvention.Cdecl, EntryPoint = "majdata_android_touch_radius")]
        internal static extern float GetRadius(int pointer);
    }
}
#endif
