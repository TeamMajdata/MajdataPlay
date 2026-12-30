#if !UNITY_OPENHARMONY || UNITY_EDITOR
#nullable enable
using ManagedBass;
using ManagedBass.Mix;
using System;

namespace MajdataPlay.IO
{
    /// <summary>Builds the stereo mix that is recorded before it is routed to the speakers of a device mixer.</summary>
    /// <remarks>
    /// Every sample joins the bus through <see cref="GetSourceMatrix"/>. The bus joins the device mixer through a speaker
    /// matrix, so neither the speaker volumes nor the speaker count reach a recorder attached to the bus.
    /// </remarks>
    internal static class BassStereoBus
    {
        /// <summary>Holds the channel count of the bus.</summary>
        public const int Channels = 2;
        /// <summary>Keeps the left and right inputs separate.</summary>
        private static readonly float[,] s_stereoSourceMatrix = { { 1f, 0f }, { 0f, 1f } };
        /// <summary>Sends the average of the left and right inputs to both sides.</summary>
        private static readonly float[,] s_monoSourceMatrix = { { 0.5f, 0.5f }, { 0.5f, 0.5f } };

        /// <summary>Gets the matrix that mixes a stereo sample into the bus.</summary>
        /// <param name="isForceMono">Whether both sides of the bus carry the same mono mix.</param>
        /// <returns>The shared matrix, with one row per bus channel; callers must not modify it.</returns>
        public static float[,] GetSourceMatrix(bool isForceMono)
        {
            return isForceMono ? s_monoSourceMatrix : s_stereoSourceMatrix;
        }

        /// <summary>Creates a bus at the sample rate of a device mixer and routes it to the speakers.</summary>
        /// <param name="outputMixer">The decoding mixer that feeds the device; it does not own the bus.</param>
        /// <param name="speakerMatrix">The speaker levels, with one row per device channel and one column per bus channel.</param>
        /// <returns>The decoding mixer handle of the bus, which the caller frees.</returns>
        /// <exception cref="ArgumentException">The matrix does not match the channels of the device mixer and the bus.</exception>
        /// <exception cref="InvalidOperationException">BASS cannot describe the device mixer, or create or route the bus.</exception>
        public static int Create(int outputMixer, float[,] speakerMatrix)
        {
            if (!Bass.ChannelGetInfo(outputMixer, out var info))
            {
                throw new InvalidOperationException($"Cannot read the BASS output mixer format: {Bass.LastError}");
            }
            // BASSmix reads the matrix without a length, so a smaller array would expose unrelated memory as speaker levels.
            var hasRowPerSpeaker = speakerMatrix.GetLength(0) == info.Channels;
            var hasColumnPerBusChannel = speakerMatrix.GetLength(1) == Channels;
            if (!hasRowPerSpeaker || !hasColumnPerBusChannel)
            {
                throw new ArgumentException($"A {speakerMatrix.GetLength(0)}x{speakerMatrix.GetLength(1)} matrix cannot route "
                    + $"{Channels} channels to {info.Channels} speakers.", nameof(speakerMatrix));
            }

            var bus = BassMix.CreateMixerStream(info.Frequency, Channels, BassFlags.MixerNonStop | BassFlags.Decode | BassFlags.Float);
            if (bus == 0)
            {
                throw new InvalidOperationException($"Cannot create the BASS stereo bus: {Bass.LastError}");
            }
            var isRouted = BassMix.MixerAddChannel(outputMixer, bus, BassFlags.MixerChanMatrix | BassFlags.MixerChanNoRampin)
                && BassMix.ChannelSetMatrix(bus, speakerMatrix);
            if (!isRouted)
            {
                var error = Bass.LastError;
                Bass.StreamFree(bus);
                throw new InvalidOperationException($"Cannot route the BASS stereo bus to the output mixer: {error}");
            }
            return bus;
        }
    }
}
#endif
