using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MajdataPlay.Platform.iOS
{
    internal static class NativeSettingsPInvoke
    {
        [DllImport("__Internal", EntryPoint = "_GetBoolSetting")]
#if GODOT
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool GetBoolSetting(string key, [MarshalAs(UnmanagedType.I1)] bool defaultValue);
#else
        public static extern bool GetBoolSetting(string key, bool defaultValue);
#endif
        [DllImport("__Internal", EntryPoint = "_GetIntSetting")]
        public static extern int GetIntSetting(string key, int defaultValue);
        [DllImport("__Internal", EntryPoint = "_GetStringSetting")]
        public static extern IntPtr GetStringSetting(string key, string defaultValue);
        [DllImport("__Internal", EntryPoint = "_FreeCString")]
        public static extern void FreeCString(IntPtr p);
    }
}
