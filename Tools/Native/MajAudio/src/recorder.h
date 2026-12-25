// A recorder of the mix.
#pragma once

#include <atomic>
#include <cstdint>
#include <memory>
#include <mutex>

#include "engine_shared.h"
#include "maj_audio.h"
#include "output.h"

namespace maj_audio {

// One callback as the recorders see it.
struct CapturedAudio {
    const float* samples;
    int32_t frames;
    int64_t first_frame;
    // The frames before this callback that were not mixed, whether the output counts them or not.
    int64_t gap_frames;
    // The time of the callback.
    int64_t time_ns;
    // Null while the output does not know its clock.
    const OutputClock* clock;
};

class Recorder : public Shared {
public:
    static MajAudioResult Create(int32_t capacity_frames, int32_t sample_rate, std::unique_ptr<Recorder>* recorder);

    // ---- Control threads. The engine calls Start and Stop under its control mutex.

    // Discards what was captured, and expects the audio thread to call Begin with the same session.
    void Start(uint64_t session);
    void Stop() { requested_session_.store(0, std::memory_order_release); }
    bool recording() const { return requested_session_.load(std::memory_order_relaxed) != 0; }
    // Returns the number of frames that were copied.
    int32_t Read(float* destination, int32_t frames);
    void GetStatus(MajAudioRecorderStatus* status);

    // ---- Audio thread

    // Links of the mixer's list of recorders.
    Recorder* next = nullptr;
    Recorder* previous = nullptr;
    bool in_mix = false;

    void Begin(uint64_t session, int64_t start_time_ns);
    // Captures one callback. Returns false once the recorder was stopped.
    bool Capture(const CapturedAudio& audio);

private:
    Recorder(std::unique_ptr<float[]> samples, int32_t capacity_frames, int32_t sample_rate);
    // Returns whether the audio thread has begun the latest session. Requires the reader mutex.
    bool begun() const { return begun_session_.load(std::memory_order_acquire) == started_session_; }
    void UpdateDelay(const CapturedAudio& audio);
    int64_t FreeFrames() const;
    void Append(const float* samples, int64_t frames);

    const std::unique_ptr<float[]> samples_;
    const int32_t capacity_;
    const double sample_rate_;

    // Zero while the recorder is stopped.
    std::atomic<uint64_t> requested_session_ { 0 };
    // Excludes a reader from the start of the next session. The audio thread never takes it.
    std::mutex reader_mutex_;
    uint64_t started_session_ = 0;

    // The frames that were ever written and read; their remainder is the place in the buffer.
    std::atomic<int64_t> written_ { 0 };
    std::atomic<int64_t> read_ { 0 };
    // Everything below belongs to this session. Published after the values were reset for it.
    std::atomic<uint64_t> begun_session_ { 0 };
    std::atomic<int64_t> first_written_ { 0 };
    std::atomic<int64_t> dropped_frames_ { 0 };
    std::atomic<int64_t> silent_frames_ { 0 };
    std::atomic<double> playback_delay_ { 0 };

    // Audio thread only.
    uint64_t session_ = 0;
    int64_t start_time_ns_ = 0;
    // The frames since the first captured one, with everything that silence replaces.
    int64_t timeline_frames_ = 0;
    bool delay_is_final_ = false;
    // Silence that has to be written before the next captured frame.
    int64_t owed_silence_ = 0;
};

} // namespace maj_audio
