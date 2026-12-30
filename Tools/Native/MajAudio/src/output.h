// The output that pulls mixed audio from the engine.
#pragma once

#include <cstdint>
#include <memory>

#include "maj_audio.h"

namespace maj_audio {

// Produces the audio of one device callback.
class OutputSource {
public:
    virtual ~OutputSource() = default;
    // Called on the audio thread. Never blocks, allocates, logs or calls the system. First_frame counts all frames of the
    // engine's lifetime and stays continuous when the device stream is created again. Gap_frames is the playback time that
    // was lost since the previous call because no device stream was running or because it stood still, or zero.
    virtual void Render(float* destination, int32_t frames, int64_t first_frame, int64_t gap_frames) = 0;
};

// Relates the engine's frame count to CLOCK_MONOTONIC.
struct OutputClock {
    // The frame, counted like first_frame, that is heard at the time.
    double frame;
    int64_t time_ns;
};

struct OutputStatus {
    bool running;
    bool low_latency;
    int32_t sample_rate;
    int32_t callback_frames;
    int32_t underruns;
    int32_t reopen_count;
};

class Output {
public:
    virtual ~Output() = default;
    // Opens the device stream and starts it. The source must outlive the output.
    virtual MajAudioResult Start(OutputSource* source) = 0;
    // Stops the stream for good. No Render call is running or follows when it returns.
    virtual void Stop() = 0;
    // Pauses and resumes the device without losing the frame count.
    virtual void SetSuspended(bool suspended) = 0;
    // Gets the latest clock without a system call that could block. Returns false while it is unknown.
    virtual bool GetClock(OutputClock* clock) const = 0;
    virtual OutputStatus GetStatus() const = 0;
};

// Creates the output of the platform, or returns null where the library was built without one.
std::unique_ptr<Output> CreateDeviceOutput(const MajAudioEngineConfig& config);

// Gets CLOCK_MONOTONIC in nanoseconds.
int64_t MonotonicNow();

} // namespace maj_audio
