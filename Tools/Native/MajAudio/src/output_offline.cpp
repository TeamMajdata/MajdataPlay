#include "output_offline.h"

namespace maj_audio {

int64_t OfflineOutput::TimeOf(int64_t frame) const {
    // Split, so that the product does not overflow after a few days.
    return frame / sample_rate_ * 1000000000 + frame % sample_rate_ * 1000000000 / sample_rate_;
}

int64_t OfflineOutput::Now() const {
    return TimeOf(rendered_frames_.load(std::memory_order_acquire));
}

void OfflineOutput::Render(float* destination, int32_t frames) {
    const int64_t first_frame = rendered_frames_.load(std::memory_order_relaxed);
    callback_frames_.store(frames, std::memory_order_relaxed);
    source_->Render(destination, frames, first_frame, 0);
    rendered_frames_.store(first_frame + frames, std::memory_order_release);
}

MajAudioResult OfflineOutput::Start(OutputSource* source) {
    source_ = source;
    return MAJ_AUDIO_OK;
}

bool OfflineOutput::GetClock(OutputClock* clock) const {
    const int64_t rendered = rendered_frames_.load(std::memory_order_acquire);
    clock->frame = static_cast<double>(rendered - latency_frames_);
    clock->time_ns = TimeOf(rendered);
    return true;
}

OutputStatus OfflineOutput::GetStatus() const {
    OutputStatus status {};
    status.running = !suspended_.load(std::memory_order_relaxed);
    status.sample_rate = sample_rate_;
    status.callback_frames = callback_frames_.load(std::memory_order_relaxed);
    return status;
}

} // namespace maj_audio
