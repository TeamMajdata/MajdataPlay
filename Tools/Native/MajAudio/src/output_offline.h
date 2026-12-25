// An output without a device that renders on demand and has its own time.
#pragma once

#include <atomic>

#include "output.h"

namespace maj_audio {

// Time is the number of rendered frames: it passes while Render runs and stands still otherwise. That makes positions and
// delays independent of the speed of the computer.
class OfflineOutput : public Output {
public:
    OfflineOutput(int32_t sample_rate, int32_t latency_frames) : sample_rate_(sample_rate), latency_frames_(latency_frames) {}

    void Render(float* destination, int32_t frames);
    // Gets the time that takes the place of MonotonicNow.
    int64_t Now() const;

    MajAudioResult Start(OutputSource* source) override;
    void Stop() override { source_ = nullptr; }
    void SetSuspended(bool suspended) override { suspended_.store(suspended, std::memory_order_relaxed); }
    bool GetClock(OutputClock* clock) const override;
    OutputStatus GetStatus() const override;

private:
    int64_t TimeOf(int64_t frame) const;

    const int32_t sample_rate_;
    const int32_t latency_frames_;
    OutputSource* source_ = nullptr;
    std::atomic<bool> suspended_ { false };
    std::atomic<int64_t> rendered_frames_ { 0 };
    std::atomic<int32_t> callback_frames_ { 0 };
};

} // namespace maj_audio
