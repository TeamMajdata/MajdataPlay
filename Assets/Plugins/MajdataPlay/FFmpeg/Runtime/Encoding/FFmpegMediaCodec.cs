#nullable enable
using System.Threading;
using UnityEngine;

namespace MajdataPlay.FFmpeg
{
    /// <summary>Holds the Android MediaCodec encoder query that the host installs for hardware encoding on Android.</summary>
    /// <remarks>
    /// On Android, <see cref="FFmpegVideoEncoder"/> chooses a hardware MediaCodec component from the candidates that
    /// <see cref="EncoderQuery"/> lists. While no query is installed, a hardware preference falls back to software encoding of the
    /// same format, as when no listed component is usable, and the fallback reason names this property. A host installs the query
    /// before it records, for example from a <see cref="RuntimeInitializeOnLoadMethodAttribute"/> method with
    /// <see cref="RuntimeInitializeLoadType.SubsystemRegistration"/>. Other platforms never use it.
    /// </remarks>
    public static class FFmpegMediaCodec
    {
        /// <summary>The first Android API level whose <c>MediaCodecInfo</c> reports hardware acceleration explicitly.</summary>
        public const int MinimumHardwareClassificationApiLevel = 29;

        /// <summary>Stores the query installed by the host, or null while none is installed.</summary>
        private static IFFmpegMediaCodecEncoderQuery? s_encoderQuery;

        /// <summary>Gets or sets the query that lists MediaCodec encoder components, or null while none is installed.</summary>
        /// <value>The installed query. The value may be read and written from any thread; an encoder reads it while it opens.</value>
        public static IFFmpegMediaCodecEncoderQuery? EncoderQuery
        {
            get
            {
                return Volatile.Read(ref s_encoderQuery);
            }
            set
            {
                Volatile.Write(ref s_encoderQuery, value);
            }
        }
    }
}
