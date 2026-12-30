#include "channel.h"

#include <algorithm>

namespace maj_audio {
namespace {

// Five milliseconds at 48000 Hz.
constexpr int32_t kVolumeRampFrames = 240;

} // namespace

ChannelState Channel::state() const {
    const uint64_t value = published_.load(std::memory_order_acquire);
    return { value >> 2, (value & 2) != 0, (value & 1) != 0 };
}

void Channel::Publish() {
    const uint64_t playing = playback_ != Playback::kIdle ? 2 : 0;
    const uint64_t ended = ended_ ? 1 : 0;
    published_.store(serial_ << 2 | playing | ended, std::memory_order_release);
}

void Channel::Apply(const Command& command, int64_t frame) {
    switch (command.type) {
        case CommandType::kPlay:
            serial_ = command.serial;
            ApplyPlay(command);
            break;
        case CommandType::kPause:
            serial_ = command.serial;
            ApplyPause(frame);
            break;
        case CommandType::kSeek:
            serial_ = command.serial;
            ApplySeek(command, frame);
            break;
        case CommandType::kVolume:
            if (audible_) {
                gain_.Approach(command.values[0], kVolumeRampFrames);
            } else {
                gain_.Set(command.values[0]);
            }
            break;
        case CommandType::kLoop:
            loop_ = command.flag;
            break;
        default:
            break;
    }
}

void Channel::ApplyPlay(const Command& command) {
    // The channel may have ended after the caller looked at it, which also means a restart.
    if (!command.flag && !ended_ && playback_ != Playback::kIdle) {
        if (waiting()) {
            Wait(command.group, is_start_);
        } else {
            Publish();
        }
        return;
    }
    if (command.flag || ended_) {
        CutOff();
        if (!Reposition(0, command.serial, command.flag)) {
            Publish();
            return;
        }
        ended_ = false;
    }
    Wait(command.group, true);
}

void Channel::ApplyPause(int64_t frame) {
    if (playback_ != Playback::kIdle) {
        CutOff();
        playback_ = Playback::kIdle;
        PushPosition(frame, position(), 0);
    }
    Publish();
}

void Channel::ApplySeek(const Command& command, int64_t frame) {
    CutOff();
    Reposition(command.target, command.serial, true);
    ended_ = false;
    if (waiting()) {
        Wait(group_, is_start_);
    } else if (playing() || command.flag) {
        Wait(command.group, false);
    } else {
        PushPosition(frame, position(), 0);
        Publish();
    }
}

void Channel::Wait(uint64_t group, bool is_start) {
    playback_ = Playback::kWaiting;
    group_ = group;
    is_start_ = is_start;
    announced_ = false;
    // The new audio starts at its full volume, because a ramp would soften its attack.
    gain_.Finish();
}

void Channel::Start(int64_t frame) {
    playback_ = Playback::kPlaying;
    history_.Push(frame, position(), rate(), is_start_);
    Publish();
}

void Channel::Announce(int64_t frame) {
    if (!announced_) {
        announced_ = true;
        history_.Push(frame, position(), 0, is_start_);
        Publish();
    }
}

void Channel::Halt() {
    if (playback_ != Playback::kIdle) {
        CutOff();
        playback_ = Playback::kIdle;
    }
}

void Channel::End(int64_t frame) {
    playback_ = Playback::kIdle;
    ended_ = true;
    audible_ = false;
    PushPosition(frame, position(), 0);
    Publish();
}

void Channel::Hold(int64_t from, int64_t until) {
    if (playing()) {
        PushPosition(from, position(), 0);
        PushPosition(until, position(), rate());
    }
}

void Channel::Mix(float* destination, int32_t frames, int64_t first_frame) {
    MixTail(destination, frames);
    if (playing()) {
        audible_ = true;
        MixAudio(destination, frames, first_frame);
        gain_.Advance(frames);
    }
}

void Channel::CutOff() {
    if (!audible_) {
        return;
    }
    audible_ = false;
    std::array<float, kTailFrames * kStereo> upcoming {};
    Peek(upcoming.data(), kTailFrames);
    // Earlier fades go on below the new one.
    for (int32_t i = 0; i < kTailFrames; ++i) {
        const float fade = gain_.current() * static_cast<float>(kTailFrames - i) / static_cast<float>(kTailFrames + 1);
        tail_[2 * i] += upcoming[2 * i] * fade;
        tail_[2 * i + 1] += upcoming[2 * i + 1] * fade;
    }
    tail_frames_ = kTailFrames;
}

void Channel::MixTail(float* destination, int32_t frames) {
    if (tail_frames_ == 0) {
        return;
    }
    const int32_t samples = kStereo * std::min(frames, tail_frames_);
    for (int32_t i = 0; i < samples; ++i) {
        destination[i] += tail_[i];
    }
    // The rest moves to the front, where the next fade is added; the vacated end must be silent for it.
    std::copy(tail_.begin() + samples, tail_.end(), tail_.begin());
    std::fill(tail_.end() - samples, tail_.end(), 0.0f);
    tail_frames_ -= samples / kStereo;
}

} // namespace maj_audio
