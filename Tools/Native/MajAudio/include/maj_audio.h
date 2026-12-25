// Public C interface of the MajAudio engine, a low-latency mixer with one output stream.
//
// Conventions
// - Every function may be called from any thread, except that one recorder has one reader and one decoder has one user.
// - Functions return a MajAudioResult unless noted otherwise: zero on success, a negative value on failure.
// - Handles are created by a *Create or *Open function and released exactly once by the matching *Destroy or *Release.
//   A null handle is rejected with MAJ_AUDIO_ERROR_ARGUMENT, and releasing a null handle does nothing.
// - Structures start with their size in bytes, which the caller sets, so later versions can append fields.
// - No function calls back into the caller: managed code never runs on a native thread.
// - Positions are seconds of the source timeline of a channel, which includes its pre-roll silence. They do not depend on the
//   playback speed: a channel at speed 2 advances its position by two seconds per second.
#ifndef MAJ_AUDIO_H
#define MAJ_AUDIO_H

#include <stdint.h>

#if defined(_WIN32)
#define MAJ_AUDIO_API __declspec(dllexport)
#else
#define MAJ_AUDIO_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

// Raised whenever a function or structure changes incompatibly. The caller compares it before anything else.
#define MAJ_AUDIO_API_VERSION 1

typedef enum MajAudioResult {
    MAJ_AUDIO_OK = 0,
    MAJ_AUDIO_ERROR_ARGUMENT = -1,
    MAJ_AUDIO_ERROR_MEMORY = -2,
    // The audio device could not be opened or started.
    MAJ_AUDIO_ERROR_DEVICE = -3,
    // The FFmpeg libraries are missing or have another major version than this library was built for.
    MAJ_AUDIO_ERROR_CODEC_LIBRARY = -4,
    // The data is no audio file, or its codec is not supported.
    MAJ_AUDIO_ERROR_FORMAT = -5,
    // Reading or decoding failed after the format had been identified.
    MAJ_AUDIO_ERROR_DECODE = -6,
    // The operation does not apply to this object, for example seeking in a progressive download.
    MAJ_AUDIO_ERROR_NOT_SUPPORTED = -7,
    // The value is not known yet, or the object is closed.
    MAJ_AUDIO_ERROR_UNAVAILABLE = -8,
    // The command queue or another fixed-size resource is full.
    MAJ_AUDIO_ERROR_BUSY = -9
} MajAudioResult;

typedef struct MajAudioEngine MajAudioEngine;
typedef struct MajAudioTrack MajAudioTrack;
typedef struct MajAudioDecoder MajAudioDecoder;
typedef struct MajAudioFeed MajAudioFeed;
typedef struct MajAudioChannel MajAudioChannel;
typedef struct MajAudioRecorder MajAudioRecorder;

MAJ_AUDIO_API int32_t MajAudio_GetApiVersion(void);

typedef enum MajAudioLogLevel {
    MAJ_AUDIO_LOG_DEBUG = 0,
    MAJ_AUDIO_LOG_INFO = 1,
    MAJ_AUDIO_LOG_WARNING = 2,
    MAJ_AUDIO_LOG_ERROR = 3
} MajAudioLogLevel;

// Removes the oldest queued log message. Returns its length in bytes without the terminator, or zero when there is none.
// A message longer than the buffer is cut. The text is UTF-8 and always terminated.
MAJ_AUDIO_API int32_t MajAudio_ReadLog(int32_t* level, char* text, int32_t capacity);

// ---------------------------------------------------------------------------------------------------------------- Engine

typedef enum MajAudioOutput {
    // The audio device of the platform. Fails with MAJ_AUDIO_ERROR_DEVICE where the library was built without one.
    MAJ_AUDIO_OUTPUT_DEVICE = 0,
    // No device: MajAudio_EngineRender produces the output on the calling thread. Used by tests.
    MAJ_AUDIO_OUTPUT_OFFLINE = 1
} MajAudioOutput;

typedef struct MajAudioEngineConfig {
    uint32_t struct_size;
    // The output and mixing rate in hertz; zero selects 48000, the only rate of the low-latency path of OpenHarmony.
    int32_t sample_rate;
    // A MajAudioOutput value.
    int32_t output;
    // Nonzero requests the low-latency path. The device may still refuse it; see MajAudioEngineStatus.low_latency.
    int32_t low_latency;
    // The frames per device callback, or zero for the size that the device prefers.
    int32_t callback_frames;
    // The latency that the offline output pretends to have, in frames.
    int32_t offline_latency_frames;
} MajAudioEngineConfig;

typedef struct MajAudioEngineStatus {
    uint32_t struct_size;
    // Nonzero while the device is pulling audio.
    int32_t running;
    // Nonzero while the device plays through its low-latency path.
    int32_t low_latency;
    int32_t sample_rate;
    int32_t callback_frames;
    // The number of channels that were mixed in the last callback.
    int32_t active_channels;
    // The device underruns since the engine was created.
    int32_t underruns;
    // How often the device stream was created again after an error or a route change.
    int32_t reopen_count;
    // How often a playing stream channel had no decoded audio in time.
    int32_t starvations;
    int32_t reserved;
    // The frames rendered since the engine was created, and the callbacks that rendered them.
    int64_t mixed_frames;
    int64_t callbacks;
    // The time from mixing a frame until it is heard, in seconds, or a negative value while it is unknown.
    double latency_seconds;
    // The average and the longest time that a callback took, relative to the duration of the audio it produced.
    double average_load;
    double peak_load;
} MajAudioEngineStatus;

MAJ_AUDIO_API int32_t MajAudio_EngineCreate(const MajAudioEngineConfig* config, MajAudioEngine** engine);
// Stops the output and releases the engine. Channels and recorders that still exist become silent and must still be
// destroyed; their other functions fail with MAJ_AUDIO_ERROR_UNAVAILABLE afterwards.
MAJ_AUDIO_API void MajAudio_EngineDestroy(MajAudioEngine* engine);
// Stops the device while the application is in the background, and starts it again. Channels keep their state and position.
MAJ_AUDIO_API int32_t MajAudio_EngineSetSuspended(MajAudioEngine* engine, int32_t suspended);
// Scales the final output from 0 to 1. Recorders receive the mix before this volume.
MAJ_AUDIO_API int32_t MajAudio_EngineSetMasterVolume(MajAudioEngine* engine, float volume);
// Sets the gains from the mixed to the output channels as {left to left, right to left, left to right, right to right}.
// Recorders receive the mix after this matrix.
MAJ_AUDIO_API int32_t MajAudio_EngineSetOutputMatrix(MajAudioEngine* engine, const float* matrix);
MAJ_AUDIO_API int32_t MajAudio_EngineGetStatus(MajAudioEngine* engine, MajAudioEngineStatus* status);
// Renders interleaved stereo frames of an offline engine, exactly like one device callback.
MAJ_AUDIO_API int32_t MajAudio_EngineRender(MajAudioEngine* engine, float* destination, int32_t frames);

// Collects the channel commands that the calling thread issues until the matching end, and applies them in the same callback.
// Channels started in one group begin at the same output frame: the group waits until all of them have decoded audio.
// Groups may be nested; the outermost end submits them. A group must end on the thread that began it.
MAJ_AUDIO_API int32_t MajAudio_EngineBeginGroup(MajAudioEngine* engine);
MAJ_AUDIO_API int32_t MajAudio_EngineEndGroup(MajAudioEngine* engine);

// ------------------------------------------------------------------------------------------------- Tracks and decoders

typedef struct MajAudioTrackInfo {
    uint32_t struct_size;
    // The format that the track decodes to.
    int32_t sample_rate;
    int32_t channels;
    int32_t reserved;
    // The exact length in frames of the track's own sample rate, without encoder delay and padding.
    int64_t frame_count;
    double duration_seconds;
    // The names of the codec and the container, for logs.
    char codec[32];
    char container[32];
} MajAudioTrackInfo;

// Opens an encoded audio file in memory. The container and the codec are detected from the content, never from a file name.
// The library copies what it needs, so the data may be released when the function returns. A track is immutable and can be
// shared by any number of channels and decoders, which keep it alive after its release.
MAJ_AUDIO_API int32_t MajAudio_TrackOpen(const void* data, int64_t size, MajAudioTrack** track);
MAJ_AUDIO_API int32_t MajAudio_TrackGetInfo(MajAudioTrack* track, MajAudioTrackInfo* info);
MAJ_AUDIO_API void MajAudio_TrackRelease(MajAudioTrack* track);

// Decodes a track outside the mixer. Zero selects the track's own sample rate or channel count.
MAJ_AUDIO_API int32_t MajAudio_DecoderCreate(MajAudioTrack* track, int32_t sample_rate, int32_t channels, MajAudioDecoder** decoder);
// Decodes interleaved float frames. Returns the frames written, zero at the end, or a negative MajAudioResult.
MAJ_AUDIO_API int32_t MajAudio_DecoderRead(MajAudioDecoder* decoder, float* destination, int32_t frames);
// Moves to an exact frame of the output format.
MAJ_AUDIO_API int32_t MajAudio_DecoderSeek(MajAudioDecoder* decoder, int64_t frame);
MAJ_AUDIO_API void MajAudio_DecoderDestroy(MajAudioDecoder* decoder);

// Receives an encoded file that is still being downloaded. Capacity limits the bytes that wait for the decoder; zero selects a
// default. Content length may be zero when it is unknown.
MAJ_AUDIO_API int32_t MajAudio_FeedCreate(int64_t content_length, int32_t capacity, MajAudioFeed** feed);
// Appends bytes without blocking. Returns the number of bytes accepted, zero while the feed is full, or
// MAJ_AUDIO_ERROR_UNAVAILABLE when nothing reads the feed any more.
MAJ_AUDIO_API int32_t MajAudio_FeedWrite(MajAudioFeed* feed, const void* data, int32_t size);
// Marks the end of the file, or a failed download when failed is nonzero. The audio received so far still plays.
MAJ_AUDIO_API int32_t MajAudio_FeedEnd(MajAudioFeed* feed, int32_t failed);
// Releases the writer's reference and ends the feed when that has not happened yet.
MAJ_AUDIO_API void MajAudio_FeedRelease(MajAudioFeed* feed);

// -------------------------------------------------------------------------------------------------------------- Channels

typedef enum MajAudioChannelMode {
    // Decodes the whole track while the channel is created. Every start is immediate; meant for sound effects.
    MAJ_AUDIO_CHANNEL_MEMORY = 0,
    // Decodes ahead on a worker thread. Meant for music.
    MAJ_AUDIO_CHANNEL_STREAM = 1
} MajAudioChannelMode;

typedef struct MajAudioChannelConfig {
    uint32_t struct_size;
    // A MajAudioChannelMode value.
    int32_t mode;
    // Nonzero lets MajAudio_ChannelSetSpeed change the speed without changing the pitch. Only for stream channels.
    int32_t enable_speed;
    int32_t reserved;
    // The silence in seconds that precedes the track on the channel's timeline.
    double pre_roll_seconds;
} MajAudioChannelConfig;

typedef struct MajAudioClip {
    // Interleaved float samples at the engine's sample rate; the library copies them.
    const float* samples;
    int32_t frames;
    // One or two.
    int32_t channels;
} MajAudioClip;

typedef struct MajAudioSequenceEvent {
    // The onset in frames of the engine's sample rate, relative to the end of the pre-roll.
    int64_t frame;
    // The index of the clip to play.
    int32_t clip;
    float volume;
} MajAudioSequenceEvent;

typedef struct MajAudioSequenceConfig {
    uint32_t struct_size;
    int32_t clip_count;
    const MajAudioClip* clips;
    // The events in any order.
    const MajAudioSequenceEvent* events;
    int32_t event_count;
    int32_t reserved;
    // The length of the timeline in frames, without the pre-roll.
    int64_t frame_count;
    double pre_roll_seconds;
} MajAudioSequenceConfig;

// Creates a stopped channel at position zero with volume 1 and speed 1.
MAJ_AUDIO_API int32_t MajAudio_ChannelCreate(MajAudioEngine* engine, MajAudioTrack* track, const MajAudioChannelConfig* config,
                                             MajAudioChannel** channel);
// Creates a stream channel that plays a download. Blocks until the format is known, so never call it on the main thread.
// The channel cannot seek. The feed stays owned by the caller, who releases it after the last write.
MAJ_AUDIO_API int32_t MajAudio_ChannelCreateFromFeed(MajAudioEngine* engine, MajAudioFeed* feed, MajAudioChannel** channel);
// Creates a channel that plays clips at exact frames. An onset cuts off the previous onset of the same clip; different clips
// overlap.
MAJ_AUDIO_API int32_t MajAudio_ChannelCreateSequence(MajAudioEngine* engine, const MajAudioSequenceConfig* config,
                                                     MajAudioChannel** channel);
MAJ_AUDIO_API void MajAudio_ChannelDestroy(MajAudioChannel* channel);

// Continues from the current position, or from the start when restart is nonzero or the channel has ended.
MAJ_AUDIO_API int32_t MajAudio_ChannelPlay(MajAudioChannel* channel, int32_t restart);
MAJ_AUDIO_API int32_t MajAudio_ChannelPause(MajAudioChannel* channel);
// Pauses and returns to position zero.
MAJ_AUDIO_API int32_t MajAudio_ChannelStop(MajAudioChannel* channel);
// Returns 1 while the channel plays or is about to play, 0 while it is paused or has ended, or a negative MajAudioResult.
MAJ_AUDIO_API int32_t MajAudio_ChannelIsPlaying(MajAudioChannel* channel);
// Moves to an exact position, clamped to the channel's length. A playing channel continues from there.
MAJ_AUDIO_API int32_t MajAudio_ChannelSetPosition(MajAudioChannel* channel, double seconds);
// Gets the position of the next frame to be mixed. A position that was just set is reported at once.
MAJ_AUDIO_API int32_t MajAudio_ChannelGetPosition(MajAudioChannel* channel, double* seconds);
// Gets the position that is being heard now, interpolated between device callbacks. It follows pauses, seeks and loops with
// the output latency. Fails with MAJ_AUDIO_ERROR_UNAVAILABLE while the device has not reported its clock.
MAJ_AUDIO_API int32_t MajAudio_ChannelGetHeardPosition(MajAudioChannel* channel, double* seconds);
MAJ_AUDIO_API int32_t MajAudio_ChannelGetLength(MajAudioChannel* channel, double* seconds);
MAJ_AUDIO_API int32_t MajAudio_ChannelSetVolume(MajAudioChannel* channel, float volume);
MAJ_AUDIO_API int32_t MajAudio_ChannelGetVolume(MajAudioChannel* channel, float* volume);
// Sets the speed from 0.25 to 4. A playing stream changes its speed after the audio that is already decoded.
MAJ_AUDIO_API int32_t MajAudio_ChannelSetSpeed(MajAudioChannel* channel, float speed);
MAJ_AUDIO_API int32_t MajAudio_ChannelGetSpeed(MajAudioChannel* channel, float* speed);
// A looping channel continues at the end of its pre-roll, without a gap.
MAJ_AUDIO_API int32_t MajAudio_ChannelSetLoop(MajAudioChannel* channel, int32_t loop);
MAJ_AUDIO_API int32_t MajAudio_ChannelGetLoop(MajAudioChannel* channel, int32_t* loop);

// ------------------------------------------------------------------------------------------------------------- Recorders

typedef struct MajAudioRecorderStatus {
    uint32_t struct_size;
    int32_t recording;
    // The frames that were lost since the last start because the buffer was full.
    int64_t dropped_frames;
    // The frames of silence that replaced audio the device never asked for, such as while its stream was created again.
    int64_t silent_frames;
    // The time from the last start until the first captured frame is heard, in seconds. Zero before the first capture.
    double playback_delay_seconds;
} MajAudioRecorderStatus;

// Creates a stopped recorder of the interleaved stereo mix that holds up to capacity_frames for a slow reader. Several
// recorders can exist at the same time.
MAJ_AUDIO_API int32_t MajAudio_RecorderCreate(MajAudioEngine* engine, int32_t capacity_frames, MajAudioRecorder** recorder);
MAJ_AUDIO_API void MajAudio_RecorderDestroy(MajAudioRecorder* recorder);
// Discards buffered frames, resets the status and starts to capture. Does nothing while recording.
MAJ_AUDIO_API int32_t MajAudio_RecorderStart(MajAudioRecorder* recorder);
// Stops capturing; the captured frames stay readable.
MAJ_AUDIO_API int32_t MajAudio_RecorderStop(MajAudioRecorder* recorder);
// Reads captured frames without blocking. Returns the frames written or a negative MajAudioResult.
MAJ_AUDIO_API int32_t MajAudio_RecorderRead(MajAudioRecorder* recorder, float* destination, int32_t frames);
MAJ_AUDIO_API int32_t MajAudio_RecorderGetStatus(MajAudioRecorder* recorder, MajAudioRecorderStatus* status);

#ifdef __cplusplus
}
#endif

#endif
