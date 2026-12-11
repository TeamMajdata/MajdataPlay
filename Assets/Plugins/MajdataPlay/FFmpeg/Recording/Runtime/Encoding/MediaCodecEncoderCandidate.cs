#nullable enable
using System;
using System.Collections.Generic;

namespace MajdataPlay.FFmpeg
{
    /// <summary>Describes one Android MediaCodec encoder component's capabilities for a single MIME type.</summary>
    /// <remarks>
    /// An <see cref="IFFmpegMediaCodecEncoderQuery"/> reads the values from <c>MediaCodecList</c>; the encoder never infers hardware
    /// support from a component name.
    /// </remarks>
    public sealed class MediaCodecEncoderCandidate
    {
        /// <summary>Gets the exact MediaCodec component name passed to FFmpeg's <c>codec_name</c> option.</summary>
        public string Name { get; }
        /// <summary>Gets whether Android reports the component as an alias of another component.</summary>
        public bool IsAlias { get; }
        /// <summary>Gets whether Android reports the component as hardware accelerated.</summary>
        public bool IsHardwareAccelerated { get; }
        /// <summary>Gets whether Android reports the component as software only.</summary>
        public bool IsSoftwareOnly { get; }
        /// <summary>Gets the Android color-format constants accepted as encoder input.</summary>
        public IReadOnlyList<int> ColorFormats { get; }
        /// <summary>Gets whether the component supports the configured size and frame rate.</summary>
        public bool SupportsSizeAndRate { get; }
        /// <summary>Gets whether the requested target bitrate lies inside the component's bitrate range.</summary>
        public bool SupportsBitRate { get; }
        /// <summary>Gets whether the component declares support for the requested bitrate mode.</summary>
        public bool SupportsBitRateMode { get; }

        /// <summary>Creates an immutable candidate description.</summary>
        /// <param name="name">The exact MediaCodec component name.</param>
        /// <param name="isAlias">Whether the component is an alias.</param>
        /// <param name="isHardwareAccelerated">Whether Android reports hardware acceleration.</param>
        /// <param name="isSoftwareOnly">Whether Android reports a software-only implementation.</param>
        /// <param name="colorFormats">The Android input color-format constants; copied by this constructor.</param>
        /// <param name="supportsSizeAndRate">Whether the configured size and frame rate are supported.</param>
        /// <param name="supportsBitRate">Whether the target bitrate is inside the supported range.</param>
        /// <param name="supportsBitRateMode">Whether the requested bitrate mode is supported.</param>
        /// <exception cref="ArgumentException">The name is null or empty.</exception>
        /// <exception cref="ArgumentNullException">The color formats are null.</exception>
        public MediaCodecEncoderCandidate(string name, bool isAlias, bool isHardwareAccelerated, bool isSoftwareOnly,
            IReadOnlyList<int> colorFormats, bool supportsSizeAndRate, bool supportsBitRate, bool supportsBitRateMode)
        {
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException("A MediaCodec component name is required.", nameof(name));
            }

            if (colorFormats == null)
            {
                throw new ArgumentNullException(nameof(colorFormats));
            }

            var formats = new int[colorFormats.Count];
            for (var i = 0; i < formats.Length; i++)
            {
                formats[i] = colorFormats[i];
            }

            Name = name;
            IsAlias = isAlias;
            IsHardwareAccelerated = isHardwareAccelerated;
            IsSoftwareOnly = isSoftwareOnly;
            ColorFormats = formats;
            SupportsSizeAndRate = supportsSizeAndRate;
            SupportsBitRate = supportsBitRate;
            SupportsBitRateMode = supportsBitRateMode;
        }
    }
}
