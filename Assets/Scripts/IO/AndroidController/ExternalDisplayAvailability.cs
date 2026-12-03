#nullable enable
using UnityEngine.Rendering;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Decides whether external display output may bind, before Java is allowed to route Unity's output. The codes match
    /// the <c>DISPLAY_*</c> constants of the Java <c>AndroidControllerBridge</c>; a blocked code keeps the game on the
    /// phone and shows its reason there, while USB input, lights and the game frame rate keep working.
    /// </summary>
    internal static class ExternalDisplayAvailability
    {
        /// <summary>External output may bind.</summary>
        public const int Available = 0;
        /// <summary>External output is unavailable with Vulkan on this device.</summary>
        public const int VulkanUnavailable = 1;
        /// <summary>External output is unavailable with the active graphics backend.</summary>
        public const int BackendUnavailable = 2;
        /// <summary>Unity's own secondary display window is active, so the external display has an ambiguous owner.</summary>
        public const int SecondaryDisplayActive = 3;

        /// <summary>
        /// Whether the Vulkan route is qualified. The surface handover (<c>PlayerFence</c>, <c>SurfaceRetirement</c>) was
        /// verified on GLES3 hardware; Vulkan is attempted as well, and a runtime route failure restores the phone through
        /// the retirement protocol. Set this to false to block external output on Vulkan before binding if a device fails
        /// qualification.
        /// </summary>
        public const bool VulkanQualified = true;

        /// <summary>Resolves the availability of external output.</summary>
        /// <param name="graphicsDevice">The active graphics backend.</param>
        /// <param name="secondaryDisplayActive">Whether Unity activated its own secondary display window.</param>
        /// <returns>One of the availability codes of this class.</returns>
        public static int Resolve(GraphicsDeviceType graphicsDevice, bool secondaryDisplayActive)
        {
            if (secondaryDisplayActive)
            {
                return SecondaryDisplayActive;
            }
            switch (graphicsDevice)
            {
                case GraphicsDeviceType.OpenGLES3:
                    return Available;
                case GraphicsDeviceType.Vulkan:
                    return VulkanQualified ? Available : VulkanUnavailable;
                default:
                    return BackendUnavailable;
            }
        }
    }
}
