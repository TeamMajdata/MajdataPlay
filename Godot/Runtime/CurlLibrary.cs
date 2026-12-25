#nullable enable
using Godot;
using System;
using System.Runtime.InteropServices;
#if !GODOT_SYSTEM_HTTP
using MajdataPlay.Net.Curl.Core.PInvoke;
#endif

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Resolves the repository's ABI-specific libcurl shim for the original HTTP handler.</summary>
    internal static class CurlLibrary
    {
        /// <summary>Installs the native library resolver before the first request or database initialization.</summary>
        /// <param name="assets">Original Unity asset root or its staged runtime equivalent.</param>
        /// <exception cref="PlatformNotSupportedException">The checkout has no plugin for the host architecture.</exception>
        /// <exception cref="DllNotFoundException">The package lacks the requested native library.</exception>
        /// <exception cref="EntryPointNotFoundException">The selected binary lacks the source project's fixed-argument API.</exception>
        internal static void Initialize(string assets)
        {
#if GODOT_ANDROID
            Net.Curl.Utils.CurlUtility.BindAndroidCertificates(ProjectSettings.GlobalizePath("user://"));
#endif
#if !GODOT_IOS && !GODOT_SYSTEM_HTTP
            var path = ResolvePath(assets);
            var library = NativeLibrary.Load(path);
            // A system libcurl cannot handle these calls. Verify the repository-specific shim before use.
            NativeLibrary.GetExport(library, "curl_unity_setopt_long");
            NativeLibrary.SetDllImportResolver(typeof(LibCurl).Assembly, (name, _, _) =>
                name == LibCurl.DLL_NAME ? library : IntPtr.Zero);
#endif
        }

#if !GODOT_IOS && !GODOT_SYSTEM_HTTP
        /// <summary>Locates the plugin in a source checkout or in a packaged player.</summary>
        /// <param name="assets">Runtime assets tree.</param>
        /// <returns>The packaged name on Android or an absolute path on desktop.</returns>
        /// <exception cref="PlatformNotSupportedException">No native binary matches the process architecture.</exception>
        private static string ResolvePath(string assets)
        {
            if (OperatingSystem.IsAndroid() || OS.GetName() == "Android")
            {
                return "libmajdata_curl.so";
            }
            var cpu = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "x86_64",
                Architecture.X86 => "x86",
                Architecture.Arm64 => "arm64",
                _ => throw new PlatformNotSupportedException("Unsupported libcurl architecture.")
            };
            var root = assets + "/Plugins/MajdataPlay/Net/Curl/Plugins/";
            if (OperatingSystem.IsMacOS())
            {
                if (!OS.HasFeature("editor"))
                {
                    return OS.GetExecutablePath().GetBaseDir() + "/../Frameworks/libmajdata_curl.dylib";
                }
                return root + "macOS/" + cpu + "/libcurl.dylib";
            }
            if (OperatingSystem.IsWindows())
            {
                return root + "Windows/" + cpu + "/libcurl.dll";
            }
            return root + "Linux/" + cpu + "/libcurl.so";
        }
#endif
    }
}
