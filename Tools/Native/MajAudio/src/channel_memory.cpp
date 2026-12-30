#include "channel_memory.h"

#include <algorithm>
#include <cstdlib>
#include <new>
#include <utility>

#include "log.h"

namespace maj_audio {
namespace {

// Enough for half a second in which a sound effect is started every four milliseconds.
constexpr uint32_t kHistoryCapacity = 128;
constexpr int64_t kDecodeFrames = 16384;

} // namespace

SampleBuffer::~SampleBuffer() {
    std::free(samples_);
}

SampleBuffer::SampleBuffer(SampleBuffer&& other) noexcept
    : samples_(std::exchange(other.samples_, nullptr)), frames_(std::exchange(other.frames_, 0)) {}

bool SampleBuffer::Resize(int64_t frames) {
    // At least one frame, because realloc may return null for zero bytes.
    const size_t bytes = static_cast<size_t>(std::max<int64_t>(frames, 1)) * kStereo * sizeof(float);
    auto* const samples = static_cast<float*>(std::realloc(samples_, bytes));
    if (!samples) {
        return false;
    }
    samples_ = samples;
    frames_ = frames;
    return true;
}

void DuplicateMono(float* samples, int64_t frames) {
    for (int64_t i = frames - 1; i >= 0; --i) {
        const float sample = samples[i];
        samples[2 * i] = sample;
        samples[2 * i + 1] = sample;
    }
}

MemoryChannel::MemoryChannel(int32_t pre_roll, int64_t content_frames)
    : Channel(pre_roll, kHistoryCapacity), length_(pre_roll + content_frames) {}

void MemoryChannel::MoveTo(int64_t frame) {
    position_ = frame;
    SeekContent(std::max<int64_t>(frame - pre_roll_, 0));
}

bool MemoryChannel::Reposition(int64_t frame, uint64_t, bool) {
    MoveTo(frame);
    return true;
}

int32_t MemoryChannel::MixPiece(float* destination, int32_t frames, const GainRamp& gain, int32_t gain_offset, int64_t position) {
    if (position < pre_roll_) {
        return static_cast<int32_t>(std::min<int64_t>(frames, pre_roll_ - position));
    }
    const auto count = static_cast<int32_t>(std::min<int64_t>(frames, length_ - position));
    MixContent(destination, position - pre_roll_, count, gain, gain_offset);
    return count;
}

void MemoryChannel::MixAudio(float* destination, int32_t frames, int64_t first_frame) {
    int32_t done = 0;
    while (true) {
        // Checked before the end of the output, so that the state says at once that the last frame has been mixed.
        if (position_ == length_) {
            if (!loop() || length_ == pre_roll_) {
                End(first_frame + done);
                return;
            }
            MoveTo(pre_roll_);
            PushPosition(first_frame + done, position(), 1);
        }
        if (done == frames) {
            return;
        }
        const int32_t count = MixPiece(destination + kStereo * done, frames - done, gain(), done, position_);
        position_ += count;
        done += count;
    }
}

void MemoryChannel::Peek(float* destination, int32_t frames) {
    const GainRamp unity(1);
    int64_t position = position_;
    for (int32_t done = 0; done < frames && position < length_;) {
        const int32_t count = MixPiece(destination + kStereo * done, frames - done, unity, 0, position);
        position += count;
        done += count;
    }
}

ClipChannel::ClipChannel(SampleBuffer samples, int32_t pre_roll)
    : MemoryChannel(pre_roll, samples.frames()), samples_(std::move(samples)) {}

MajAudioResult ClipChannel::DecodeAll(Track* track, int32_t sample_rate, SampleBuffer* samples) {
    const int32_t channels = std::min(track->info().channels, kStereo);
    std::unique_ptr<Decoder> decoder;
    const MajAudioResult result = track->CreateDecoder(sample_rate, channels, &decoder);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    // One frame more than expected lets the decoder reach its end without another allocation.
    int64_t capacity = std::max<int64_t>(track->FrameCountAt(sample_rate), 0) + 1;
    int64_t frames = 0;
    while (true) {
        if (!samples->Resize(capacity)) {
            return MAJ_AUDIO_ERROR_MEMORY;
        }
        while (frames < capacity) {
            const auto wanted = static_cast<int32_t>(std::min(capacity - frames, kDecodeFrames));
            const int32_t count = decoder->Read(samples->data() + channels * frames, wanted);
            if (count > 0) {
                frames += count;
                continue;
            }
            if (count < 0 && frames == 0) {
                return static_cast<MajAudioResult>(count);
            }
            if (count < 0) {
                Log(MAJ_AUDIO_LOG_WARNING, "[Clip] Decoding failed with %d; the clip ends after %lld frames", count,
                    static_cast<long long>(frames));
            }
            samples->Resize(frames);
            if (channels == 1) {
                DuplicateMono(samples->data(), frames);
            }
            return MAJ_AUDIO_OK;
        }
        capacity += sample_rate;
    }
}

MajAudioResult ClipChannel::Create(Track* track, int32_t sample_rate, int32_t pre_roll, std::unique_ptr<Channel>* channel) {
    SampleBuffer samples;
    const MajAudioResult result = DecodeAll(track, sample_rate, &samples);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    channel->reset(new (std::nothrow) ClipChannel(std::move(samples), pre_roll));
    return *channel ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_MEMORY;
}

void ClipChannel::MixContent(float* destination, int64_t frame, int32_t frames, const GainRamp& gain, int32_t gain_offset) {
    gain.Mix(destination, samples_.data() + kStereo * frame, frames, gain_offset, 1);
}

} // namespace maj_audio
