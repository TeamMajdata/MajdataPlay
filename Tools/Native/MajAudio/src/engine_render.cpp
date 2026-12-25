// The part of the engine that runs on the audio thread: no locks, no allocation, no waiting, no logging. At the end are the
// functions that take its place while there is no such thread.
#include <algorithm>
#include <chrono>
#include <thread>
#include <utility>

#include "engine.h"

namespace maj_audio {
namespace {

// Five milliseconds at 48000 Hz.
constexpr int32_t kRampFrames = 240;
constexpr double kLatencySmoothing = 0.05;

} // namespace

void Engine::Render(float* destination, int32_t frames, int64_t first_frame, int64_t gap_frames) {
    const int64_t started_ns = MonotonicNow();
    std::fill_n(destination, kStereo * frames, 0.0f);
    if (mixing_.exchange(true, std::memory_order_acquire)) {
        // A control thread has just begun to apply commands because no callback had arrived for long. Waiting for it is not
        // allowed here, and one more silent callback after such a pause is not heard. The next one records the pause.
        unmixed_gap_frames_ += gap_frames;
        // The callbacks are back, so no control thread takes their place again.
        last_callback_ns_.store(started_ns, std::memory_order_relaxed);
        return;
    }
    gap_frames += std::exchange(unmixed_gap_frames_, 0);
    if (first_frame != next_frame_) {
        gap_frames += first_frame - next_frame_;
        for (Channel* channel = channels_.first(); channel; channel = channel->next) {
            channel->Hold(next_frame_, first_frame);
        }
    }
    OutputClock clock {};
    const bool has_clock = output_->GetClock(&clock);
    const int64_t now = Now();
    if (has_clock) {
        const double latency = static_cast<double>(clock.time_ns - now) / 1e9
            + (static_cast<double>(first_frame) - clock.frame) / sample_rate_;
        const double previous = latency_seconds_.load(std::memory_order_relaxed);
        const double smooth = previous < 0 ? latency : previous + kLatencySmoothing * (latency - previous);
        latency_seconds_.store(std::max(smooth, 0.0), std::memory_order_relaxed);
    } else {
        latency_seconds_.store(-1, std::memory_order_relaxed);
    }

    ApplyCommands(first_frame);
    MixChannels(destination, frames, first_frame);
    matrix_.Apply(destination, frames);
    Capture({ destination, frames, first_frame, gap_frames, now, has_clock ? &clock : nullptr });
    master_.Scale(destination, frames);
    master_.Advance(frames);
    Clamp(destination, frames);

    next_frame_ = first_frame + frames;
    mixed_frames_.store(next_frame_, std::memory_order_release);
    MeasureLoad(started_ns, frames);
    mixing_.store(false, std::memory_order_release);
}

void Engine::MeasureLoad(int64_t started_ns, int32_t frames) {
    const int64_t finished_ns = MonotonicNow();
    const int64_t duration_ns = finished_ns - started_ns;
    busy_ns_ += duration_ns;
    const double load = static_cast<double>(duration_ns) * sample_rate_ / (1e9 * frames);
    if (load > peak_load_.load(std::memory_order_relaxed)) {
        peak_load_.store(load, std::memory_order_relaxed);
    }
    average_load_.store(static_cast<double>(busy_ns_) * sample_rate_ / (1e9 * static_cast<double>(next_frame_)),
                        std::memory_order_relaxed);
    callbacks_.store(callbacks_.load(std::memory_order_relaxed) + 1, std::memory_order_relaxed);
    last_callback_ns_.store(finished_ns, std::memory_order_relaxed);
}

void Engine::ApplyCommands(int64_t frame) {
    commands_.Drain([this, frame](const Command& command) { Apply(command, frame); });
    HaltClosedChannels();
    StartReadyGroups(frame);
}

void Engine::Apply(const Command& command, int64_t frame) {
    switch (command.type) {
        case CommandType::kMasterVolume:
            ApplyMasterVolume(command.values[0]);
            return;
        case CommandType::kOutputMatrix:
            ApplyOutputMatrix(command.values);
            return;
        case CommandType::kRecord:
            if (!command.recorder->closed()) {
                command.recorder->Begin(command.serial, command.target);
                if (!command.recorder->in_mix) {
                    command.recorder->in_mix = true;
                    command.recorder->AddReference();
                    recorders_.Append(command.recorder);
                }
            }
            Release(command.recorder);
            return;
        default:
            break;
    }
    if (!command.channel->closed()) {
        command.channel->Apply(command, frame);
        if (command.channel->active() && !command.channel->in_mix) {
            AddToMix(command.channel);
        }
    }
    Release(command.channel);
}

void Engine::ApplyMasterVolume(float volume) {
    // Nothing clicks while nothing plays, and the first sound shall already have the new volume.
    if (active_channels_.load(std::memory_order_relaxed) == 0) {
        master_.Set(volume);
    } else {
        master_.Approach(volume, kRampFrames);
    }
}

void Engine::ApplyOutputMatrix(const float* gains) {
    if (active_channels_.load(std::memory_order_relaxed) == 0) {
        matrix_.Set(gains);
    } else {
        matrix_.Approach(gains, kRampFrames);
    }
}

void Engine::HaltClosedChannels() {
    for (Channel* channel = channels_.first(); channel; channel = channel->next) {
        if (channel->closed()) {
            channel->Halt();
        }
    }
}

void Engine::StartReadyGroups(int64_t frame) {
    ++group_checks_;
    for (Channel* channel = channels_.first(); channel; channel = channel->next) {
        if (!channel->waiting() || channel->group_check == group_checks_) {
            continue;
        }
        const uint64_t group = channel->group();
        bool ready = true;
        for (Channel* member = channel; member; member = member->next) {
            if (member->waiting() && member->group() == group) {
                member->group_check = group_checks_;
                ready = member->Ready() && ready;
            }
        }
        for (Channel* member = channel; member; member = member->next) {
            if (!member->waiting() || member->group() != group) {
                continue;
            }
            if (ready) {
                member->Start(frame);
            } else {
                member->Announce(frame);
            }
        }
    }
}

void Engine::AddToMix(Channel* channel) {
    channel->in_mix = true;
    channel->AddReference();
    channels_.Append(channel);
}

void Engine::RemoveFromMix(Channel* channel) {
    channels_.Remove(channel);
    channel->in_mix = false;
    Release(channel);
}

void Engine::MixChannels(float* destination, int32_t frames, int64_t first_frame) {
    int32_t active = 0;
    for (Channel* channel = channels_.first(); channel;) {
        Channel* const next = channel->next;
        active += channel->playing() ? 1 : 0;
        channel->Mix(destination, frames, first_frame);
        if (!channel->active()) {
            RemoveFromMix(channel);
        }
        channel = next;
    }
    active_channels_.store(active, std::memory_order_relaxed);
}

void Engine::RemoveRecorder(Recorder* recorder) {
    recorders_.Remove(recorder);
    recorder->in_mix = false;
    Release(recorder);
}

void Engine::Capture(const CapturedAudio& audio) {
    for (Recorder* recorder = recorders_.first(); recorder;) {
        Recorder* const next = recorder->next;
        if (recorder->closed() || !recorder->Capture(audio)) {
            RemoveRecorder(recorder);
        }
        recorder = next;
    }
}

MajAudioResult Engine::RenderOffline(float* destination, int32_t frames) {
    if (!offline_) {
        return MAJ_AUDIO_ERROR_NOT_SUPPORTED;
    }
    std::lock_guard<std::mutex> lock(pump_mutex_);
    if (!offline_->GetStatus().running) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    // Rendering is faster than playback, so the workers would fall behind. Waiting for them here, before the part that must
    // not wait, makes the result independent of the speed of the threads.
    while (true) {
        PumpLocked();
        bool decoded = true;
        for (Channel* channel = channels_.first(); channel; channel = channel->next) {
            decoded = channel->HasDecoded(frames) && decoded;
        }
        if (decoded) {
            break;
        }
        std::this_thread::sleep_for(std::chrono::microseconds(100));
    }
    offline_->Render(destination, frames);
    return MAJ_AUDIO_OK;
}

void Engine::ApplyCommandsWithoutOutput() {
    std::lock_guard<std::mutex> lock(pump_mutex_);
    PumpLocked();
}

void Engine::PumpLocked() {
    if (mixing_.exchange(true, std::memory_order_acquire)) {
        return;
    }
    ApplyCommands(next_frame_);
    for (Channel* channel = channels_.first(); channel;) {
        Channel* const next = channel->next;
        if (channel->closed()) {
            RemoveFromMix(channel);
        }
        channel = next;
    }
    for (Recorder* recorder = recorders_.first(); recorder;) {
        Recorder* const next = recorder->next;
        if (recorder->closed()) {
            RemoveRecorder(recorder);
        }
        recorder = next;
    }
    mixing_.store(false, std::memory_order_release);
}

void Engine::DropEverything() {
    std::lock_guard<std::mutex> lock(pump_mutex_);
    commands_.Drain([this](const Command& command) {
        Release(command.channel);
        Release(command.recorder);
    });
    while (Channel* const channel = channels_.first()) {
        RemoveFromMix(channel);
    }
    while (Recorder* const recorder = recorders_.first()) {
        RemoveRecorder(recorder);
    }
}

} // namespace maj_audio
