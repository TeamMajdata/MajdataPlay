#include "recorder.h"

#include <algorithm>
#include <new>
#include <utility>

#include "engine_mix.h"

namespace maj_audio {
namespace {

constexpr double kNanosecondsPerSecond = 1e9;

void StoreSum(std::atomic<int64_t>* counter, int64_t value) {
    // Only the audio thread writes the counters.
    counter->store(counter->load(std::memory_order_relaxed) + value, std::memory_order_relaxed);
}

} // namespace

Recorder::Recorder(std::unique_ptr<float[]> samples, int32_t capacity_frames, int32_t sample_rate)
    : samples_(std::move(samples)), capacity_(capacity_frames), sample_rate_(sample_rate) {}

MajAudioResult Recorder::Create(int32_t capacity_frames, int32_t sample_rate, std::unique_ptr<Recorder>* recorder) {
    std::unique_ptr<float[]> samples(new (std::nothrow) float[static_cast<size_t>(capacity_frames) * kStereo]);
    if (!samples) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    recorder->reset(new (std::nothrow) Recorder(std::move(samples), capacity_frames, sample_rate));
    return *recorder ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_MEMORY;
}

void Recorder::Start(uint64_t session) {
    std::lock_guard<std::mutex> lock(reader_mutex_);
    started_session_ = session;
    read_.store(written_.load(std::memory_order_acquire), std::memory_order_release);
    requested_session_.store(session, std::memory_order_release);
}

int32_t Recorder::Read(float* destination, int32_t frames) {
    std::lock_guard<std::mutex> lock(reader_mutex_);
    if (!begun()) {
        return 0;
    }
    // A callback of the previous session may have written once more after the start of this one.
    const int64_t read = std::max(read_.load(std::memory_order_relaxed), first_written_.load(std::memory_order_relaxed));
    const int64_t available = written_.load(std::memory_order_acquire) - read;
    const auto count = static_cast<int32_t>(std::min<int64_t>(frames, available));
    const int64_t place = read % capacity_;
    const int64_t first = std::min<int64_t>(count, capacity_ - place);
    std::copy_n(samples_.get() + kStereo * place, kStereo * first, destination);
    std::copy_n(samples_.get(), kStereo * (count - first), destination + kStereo * first);
    read_.store(read + count, std::memory_order_release);
    return count;
}

void Recorder::GetStatus(MajAudioRecorderStatus* status) {
    std::lock_guard<std::mutex> lock(reader_mutex_);
    status->recording = recording();
    status->dropped_frames = 0;
    status->silent_frames = 0;
    status->playback_delay_seconds = 0;
    if (begun()) {
        status->dropped_frames = dropped_frames_.load(std::memory_order_relaxed);
        status->silent_frames = silent_frames_.load(std::memory_order_relaxed);
        status->playback_delay_seconds = playback_delay_.load(std::memory_order_relaxed);
    }
}

// ------------------------------------------------------------------------------------------------------------ Audio thread

void Recorder::Begin(uint64_t session, int64_t start_time_ns) {
    session_ = session;
    start_time_ns_ = start_time_ns;
    timeline_frames_ = 0;
    delay_is_final_ = false;
    owed_silence_ = 0;
    first_written_.store(written_.load(std::memory_order_relaxed), std::memory_order_relaxed);
    dropped_frames_.store(0, std::memory_order_relaxed);
    silent_frames_.store(0, std::memory_order_relaxed);
    playback_delay_.store(0, std::memory_order_relaxed);
    begun_session_.store(session, std::memory_order_release);
}

bool Recorder::Capture(const CapturedAudio& audio) {
    if (requested_session_.load(std::memory_order_acquire) != session_) {
        return false;
    }
    // A gap before the first captured frame lies before the recording.
    if (timeline_frames_ > 0 && audio.gap_frames > 0) {
        timeline_frames_ += audio.gap_frames;
        owed_silence_ += audio.gap_frames;
        StoreSum(&silent_frames_, audio.gap_frames);
    }
    if (!delay_is_final_) {
        UpdateDelay(audio);
    }
    timeline_frames_ += audio.frames;

    const int64_t silence = std::min(owed_silence_, FreeFrames());
    Append(nullptr, silence);
    owed_silence_ -= silence;
    if (owed_silence_ > 0 || FreeFrames() < audio.frames) {
        // Silence takes the place of lost audio as soon as there is room, so that later frames keep their time.
        owed_silence_ += audio.frames;
        StoreSum(&dropped_frames_, audio.frames);
        return true;
    }
    Append(audio.samples, audio.frames);
    return true;
}

void Recorder::UpdateDelay(const CapturedAudio& audio) {
    if (audio.clock) {
        // The clock does not count the time without a device stream, so only the distance to this callback can be used.
        const double frames_since_first = static_cast<double>(timeline_frames_) + audio.clock->frame
            - static_cast<double>(audio.first_frame);
        const double clock_time = static_cast<double>(audio.clock->time_ns - start_time_ns_) / kNanosecondsPerSecond;
        playback_delay_.store(std::max(0.0, clock_time - frames_since_first / sample_rate_), std::memory_order_relaxed);
        delay_is_final_ = true;
    } else if (timeline_frames_ == 0) {
        // Until the latency is known, the delay covers only the wait for the first callback.
        playback_delay_.store(static_cast<double>(audio.time_ns - start_time_ns_) / kNanosecondsPerSecond, std::memory_order_relaxed);
    }
}

int64_t Recorder::FreeFrames() const {
    return capacity_ - (written_.load(std::memory_order_relaxed) - read_.load(std::memory_order_acquire));
}

void Recorder::Append(const float* samples, int64_t frames) {
    if (frames == 0) {
        return;
    }
    const int64_t written = written_.load(std::memory_order_relaxed);
    const int64_t place = written % capacity_;
    const int64_t first = std::min(frames, capacity_ - place);
    float* const target = samples_.get() + kStereo * place;
    if (samples) {
        std::copy_n(samples, kStereo * first, target);
        std::copy_n(samples + kStereo * first, kStereo * (frames - first), samples_.get());
    } else {
        std::fill_n(target, kStereo * first, 0.0f);
        std::fill_n(samples_.get(), kStereo * (frames - first), 0.0f);
    }
    written_.store(written + frames, std::memory_order_release);
}

} // namespace maj_audio
