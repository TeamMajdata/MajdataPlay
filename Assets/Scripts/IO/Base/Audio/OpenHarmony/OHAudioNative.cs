#if UNITY_OPENHARMONY || UNITY_EDITOR
using System;
using System.Runtime.InteropServices;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Declares the C interface of the MajAudio library, which Tools/Native/MajAudio/include/maj_audio.h documents.</summary>
    /// <remarks>
    /// Every parameter is blittable and the library never calls back, so IL2CPP needs no marshalling code or reverse P/Invoke.
    /// Functions return an <see cref="OHAudioResult"/>, or a count that is negative on failure. The handle classes own the
    /// pointers; nothing else calls these functions.
    /// </remarks>
    internal static unsafe class OHAudioNative
    {
        /// <summary>The interface version these declarations match.</summary>
        internal const int ApiVersion = 1;

        /// <summary>The base name of the library.</summary>
        private const string Library = "MajAudio";

        /// <summary>Gets the interface version of the loaded library.</summary>
        /// <returns>The version to compare with <see cref="ApiVersion"/>.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_GetApiVersion", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int GetApiVersion();

        /// <summary>Removes the oldest queued log message.</summary>
        /// <param name="level">Receives the severity.</param>
        /// <param name="text">Receives the terminated UTF-8 text.</param>
        /// <param name="capacity">The size of <paramref name="text"/> in bytes.</param>
        /// <returns>The length of the text in bytes, or zero when no message is queued.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ReadLog", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int ReadLog(OHAudioLogLevel* level, byte* text, int capacity);

        /// <summary>Creates an engine and starts its output.</summary>
        /// <param name="config">The output selection.</param>
        /// <param name="engine">Receives the engine.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_EngineCreate", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult EngineCreate(OHAudioEngineConfig* config, IntPtr* engine);

        /// <summary>Stops the output and releases an engine.</summary>
        /// <param name="engine">The engine.</param>
        [DllImport(Library, EntryPoint = "MajAudio_EngineDestroy", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void EngineDestroy(IntPtr engine);

        /// <summary>Stops or restarts the device without changing any channel.</summary>
        /// <param name="engine">The engine.</param>
        /// <param name="suspended">Nonzero to stop the device.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_EngineSetSuspended", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult EngineSetSuspended(IntPtr engine, int suspended);

        /// <summary>Scales the output after the recorders have captured it.</summary>
        /// <param name="engine">The engine.</param>
        /// <param name="volume">The linear volume from 0 to 1.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_EngineSetMasterVolume", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult EngineSetMasterVolume(IntPtr engine, float volume);

        /// <summary>Sets the gains from the mixed to the output channels.</summary>
        /// <param name="engine">The engine.</param>
        /// <param name="matrix">Four gains: left to left, right to left, left to right, right to right.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_EngineSetOutputMatrix", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult EngineSetOutputMatrix(IntPtr engine, float* matrix);

        /// <summary>Reads the state of an engine.</summary>
        /// <param name="engine">The engine.</param>
        /// <param name="status">Receives the state; its size field is set by the caller.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_EngineGetStatus", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult EngineGetStatus(IntPtr engine, OHAudioEngineStatus* status);

        /// <summary>Renders frames of an offline engine; the validation project uses it instead of a device.</summary>
        /// <param name="engine">The engine.</param>
        /// <param name="destination">Receives interleaved stereo samples.</param>
        /// <param name="frames">The number of frames to render.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_EngineRender", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult EngineRender(IntPtr engine, float* destination, int frames);

        /// <summary>Starts to collect the channel commands of the calling thread.</summary>
        /// <param name="engine">The engine.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_EngineBeginGroup", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult EngineBeginGroup(IntPtr engine);

        /// <summary>Submits the commands collected since the matching begin.</summary>
        /// <param name="engine">The engine.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_EngineEndGroup", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult EngineEndGroup(IntPtr engine);

        /// <summary>Opens an encoded file and copies what the library needs of it.</summary>
        /// <param name="data">The encoded file.</param>
        /// <param name="size">The size of the file in bytes.</param>
        /// <param name="track">Receives the track.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_TrackOpen", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult TrackOpen(byte* data, long size, IntPtr* track);

        /// <summary>Describes a track.</summary>
        /// <param name="track">The track.</param>
        /// <param name="info">Receives the description; its size field is set by the caller.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_TrackGetInfo", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult TrackGetInfo(IntPtr track, OHAudioTrackInfo* info);

        /// <summary>Releases the caller's reference to a track.</summary>
        /// <param name="track">The track.</param>
        [DllImport(Library, EntryPoint = "MajAudio_TrackRelease", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void TrackRelease(IntPtr track);

        /// <summary>Creates a decoder outside the mixer.</summary>
        /// <param name="track">The track.</param>
        /// <param name="sampleRate">The rate to decode to in hertz.</param>
        /// <param name="channels">The channel count to decode to.</param>
        /// <param name="decoder">Receives the decoder.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_DecoderCreate", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult DecoderCreate(IntPtr track, int sampleRate, int channels, IntPtr* decoder);

        /// <summary>Decodes the next interleaved frames.</summary>
        /// <param name="decoder">The decoder.</param>
        /// <param name="destination">Receives the samples.</param>
        /// <param name="frames">The number of frames that fit.</param>
        /// <returns>The frames written, zero at the end, or a negative result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_DecoderRead", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int DecoderRead(IntPtr decoder, float* destination, int frames);

        /// <summary>Releases a decoder.</summary>
        /// <param name="decoder">The decoder.</param>
        [DllImport(Library, EntryPoint = "MajAudio_DecoderDestroy", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void DecoderDestroy(IntPtr decoder);

        /// <summary>Creates a feed for a file that is still being downloaded.</summary>
        /// <param name="contentLength">The size of the file in bytes, or zero when unknown.</param>
        /// <param name="capacity">The bytes that may wait for the decoder, or zero for a default.</param>
        /// <param name="feed">Receives the feed.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_FeedCreate", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult FeedCreate(long contentLength, int capacity, IntPtr* feed);

        /// <summary>Appends bytes to a feed without blocking.</summary>
        /// <param name="feed">The feed.</param>
        /// <param name="data">The bytes.</param>
        /// <param name="size">The number of bytes.</param>
        /// <returns>The bytes accepted, zero while the feed is full, or a negative result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_FeedWrite", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int FeedWrite(IntPtr feed, byte* data, int size);

        /// <summary>Marks the end of a feed.</summary>
        /// <param name="feed">The feed.</param>
        /// <param name="failed">Nonzero when the download failed.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_FeedEnd", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult FeedEnd(IntPtr feed, int failed);

        /// <summary>Releases the writer's reference to a feed.</summary>
        /// <param name="feed">The feed.</param>
        [DllImport(Library, EntryPoint = "MajAudio_FeedRelease", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void FeedRelease(IntPtr feed);

        /// <summary>Creates a stopped channel that plays a track.</summary>
        /// <param name="engine">The engine.</param>
        /// <param name="track">The track, which the channel keeps alive.</param>
        /// <param name="config">The channel options.</param>
        /// <param name="channel">Receives the channel.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelCreate", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelCreate(IntPtr engine, IntPtr track, OHAudioChannelConfig* config, IntPtr* channel);

        /// <summary>Creates a stopped channel that plays a download; blocks until the format is known.</summary>
        /// <param name="engine">The engine.</param>
        /// <param name="feed">The feed that receives the download.</param>
        /// <param name="channel">Receives the channel.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelCreateFromFeed", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelCreateFromFeed(IntPtr engine, IntPtr feed, IntPtr* channel);

        /// <summary>Creates a stopped channel that plays clips at exact frames.</summary>
        /// <param name="engine">The engine.</param>
        /// <param name="config">The clips and their onsets, which the library copies.</param>
        /// <param name="channel">Receives the channel.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelCreateSequence", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelCreateSequence(IntPtr engine, OHAudioSequenceConfig* config, IntPtr* channel);

        /// <summary>Stops and releases a channel.</summary>
        /// <param name="channel">The channel.</param>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelDestroy", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void ChannelDestroy(IntPtr channel);

        /// <summary>Starts a channel.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="restart">Nonzero to start at position zero.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelPlay", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelPlay(IntPtr channel, int restart);

        /// <summary>Pauses a channel at its position.</summary>
        /// <param name="channel">The channel.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelPause", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelPause(IntPtr channel);

        /// <summary>Pauses a channel and returns it to position zero.</summary>
        /// <param name="channel">The channel.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelStop", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelStop(IntPtr channel);

        /// <summary>Reports whether a channel plays or is about to play.</summary>
        /// <param name="channel">The channel.</param>
        /// <returns>One, zero, or a negative result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelIsPlaying", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int ChannelIsPlaying(IntPtr channel);

        /// <summary>Moves a channel.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="seconds">The position, clamped to the length.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelSetPosition", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelSetPosition(IntPtr channel, double seconds);

        /// <summary>Gets the position of the next frame to be mixed.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="seconds">Receives the position.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelGetPosition", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelGetPosition(IntPtr channel, double* seconds);

        /// <summary>Gets the position that is being heard now.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="seconds">Receives the position.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelGetHeardPosition", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelGetHeardPosition(IntPtr channel, double* seconds);

        /// <summary>Gets the length of a channel, including its pre-roll.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="seconds">Receives the length.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelGetLength", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelGetLength(IntPtr channel, double* seconds);

        /// <summary>Sets the linear volume of a channel.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="volume">The volume.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelSetVolume", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelSetVolume(IntPtr channel, float volume);

        /// <summary>Gets the linear volume of a channel.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="volume">Receives the volume.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelGetVolume", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelGetVolume(IntPtr channel, float* volume);

        /// <summary>Sets the speed of a channel created with speed changes.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="speed">The speed from 0.25 to 4.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelSetSpeed", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelSetSpeed(IntPtr channel, float speed);

        /// <summary>Gets the speed of a channel.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="speed">Receives the speed.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelGetSpeed", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelGetSpeed(IntPtr channel, float* speed);

        /// <summary>Sets whether a channel starts again at its end.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="loop">Nonzero to loop.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelSetLoop", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelSetLoop(IntPtr channel, int loop);

        /// <summary>Gets whether a channel starts again at its end.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="loop">Receives nonzero when it loops.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_ChannelGetLoop", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult ChannelGetLoop(IntPtr channel, int* loop);

        /// <summary>Creates a stopped recorder of the stereo mix.</summary>
        /// <param name="engine">The engine.</param>
        /// <param name="capacityFrames">The frames held for a slow reader.</param>
        /// <param name="recorder">Receives the recorder.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_RecorderCreate", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult RecorderCreate(IntPtr engine, int capacityFrames, IntPtr* recorder);

        /// <summary>Releases a recorder.</summary>
        /// <param name="recorder">The recorder.</param>
        [DllImport(Library, EntryPoint = "MajAudio_RecorderDestroy", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void RecorderDestroy(IntPtr recorder);

        /// <summary>Discards captured frames and starts to capture.</summary>
        /// <param name="recorder">The recorder.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_RecorderStart", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult RecorderStart(IntPtr recorder);

        /// <summary>Stops capturing and keeps the captured frames.</summary>
        /// <param name="recorder">The recorder.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_RecorderStop", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult RecorderStop(IntPtr recorder);

        /// <summary>Moves captured frames into a buffer without blocking.</summary>
        /// <param name="recorder">The recorder.</param>
        /// <param name="destination">Receives interleaved stereo samples.</param>
        /// <param name="frames">The number of frames that fit.</param>
        /// <returns>The frames written or a negative result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_RecorderRead", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int RecorderRead(IntPtr recorder, float* destination, int frames);

        /// <summary>Reads the state of a recorder.</summary>
        /// <param name="recorder">The recorder.</param>
        /// <param name="status">Receives the state; its size field is set by the caller.</param>
        /// <returns>The result.</returns>
        [DllImport(Library, EntryPoint = "MajAudio_RecorderGetStatus", CallingConvention = CallingConvention.Cdecl)]
        internal static extern OHAudioResult RecorderGetStatus(IntPtr recorder, OHAudioRecorderStatus* status);
    }
}
#endif
