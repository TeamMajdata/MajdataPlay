#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Supplies the device description that the original startup log reads from Unity's SystemInfo.</summary>
    internal static class HostSystemInfo
    {
        /// <summary>The number of bytes in the unit used by Unity.</summary>
        private const long BytesPerMegabyte = 1024 * 1024;

        /// <summary>Gets the operating system name, version and architecture.</summary>
        internal static string operatingSystem => $"{OS.GetDistributionName()} {OS.GetVersion()} {Engine.GetArchitectureName()}";

        /// <summary>Gets the device model, or a generic name where the system does not report one.</summary>
        internal static string deviceModel => OS.GetModelName();

        /// <summary>Gets Unity's name of the device class.</summary>
        internal static string deviceType => OS.HasFeature("mobile") ? "Handheld" : "Desktop";

        /// <summary>Gets the processor name.</summary>
        internal static string processorType => OS.GetProcessorName();

        /// <summary>Gets the physical memory in megabytes, or -1 when it is unknown.</summary>
        internal static int systemMemorySize
        {
            get
            {
                var bytes = OS.GetMemoryInfo()["physical"].AsInt64();
                return bytes < 0 ? -1 : (int)(bytes / BytesPerMegabyte);
            }
        }

        /// <summary>Gets the name of the active graphics adapter, which is empty in headless mode.</summary>
        internal static string graphicsDeviceName => RenderingServer.GetVideoAdapterName();

        /// <summary>Gets the active rendering driver and its API version.</summary>
        internal static string graphicsDeviceType
            => $"{RenderingServer.GetCurrentRenderingDriverName()} {RenderingServer.GetVideoAdapterApiVersion()}".TrimEnd();
    }
}
