using UnityEngine;

#nullable enable

namespace MajdataPlay.Rendering
{
    /// <summary>
    /// Requests the sample count of the system backbuffer. Unity 6 has a dedicated screen setting; before it, the
    /// backbuffer follows the MSAA of the current quality level, so that setting is changed instead.
    /// </summary>
    internal static class MajScreenSamples
    {
        /// <summary>Gets whether the platform supports a multisampled backbuffer, so that a request has an effect.</summary>
        internal static bool IsConfigurable
        {
            get
            {
#if UNITY_6000_0_OR_NEWER
                return SystemInfo.supportsMultisampledBackBuffer;
#else
                // The capability is not queryable. The Editor is excluded, because a request there edits the project.
                return !Application.isEditor;
#endif
            }
        }

        /// <summary>
        /// Gets the requested sample count. On Unity 6, 0 means that the backbuffer follows the quality level.
        /// </summary>
        internal static int Requested
        {
            get
            {
#if UNITY_6000_0_OR_NEWER
                return Screen.msaaSamples;
#else
                // The quality setting stores 0 for a single sample.
                return Mathf.Max(1, QualitySettings.antiAliasing);
#endif
            }
        }

        /// <summary>Requests a backbuffer sample count, which may take effect only in the next frame.</summary>
        /// <param name="samples">The sample count, or an earlier value of <see cref="Requested"/> to restore it.</param>
        internal static void Request(int samples)
        {
#if UNITY_6000_0_OR_NEWER
            Screen.SetMSAASamples(samples);
#else
            QualitySettings.antiAliasing = samples;
#endif
        }
    }
}
