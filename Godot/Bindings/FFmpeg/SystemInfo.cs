#nullable enable
namespace UnityEngine
{
    /// <summary>Exposes optional PCI IDs for the original hardware device selector.</summary>
    public static class SystemInfo
    {
        /// <summary>Gets or sets the active renderer vendor ID, or zero if unavailable.</summary>
        public static int graphicsDeviceVendorID { get; set; }

        /// <summary>Gets or sets the active renderer device ID, or zero if unavailable.</summary>
        public static int graphicsDeviceID { get; set; }
    }
}
