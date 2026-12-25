#nullable enable
using UnityEngine.Scripting;

namespace MajdataPlay.Settings
{
    /// <summary>Selects the input path to an Android hardware video encoder without changing the codec.</summary>
    [Preserve]
    public enum AndroidCaptureModeOption
    {
        /// <summary>Try Vulkan surface input first and retry with readback if setup is unsupported.</summary>
        Auto,
        /// <summary>Require the Vulkan input surface and fail when it is unavailable.</summary>
        Surface,
        /// <summary>Always read the camera pixels back for MediaCodec buffer input.</summary>
        Compatibility
    }
}
