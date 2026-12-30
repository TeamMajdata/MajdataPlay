#include "decoder_resampler.h"

#include <algorithm>
#include <new>
#include <numeric>
#include <utility>

#include "log.h"

namespace maj_audio {
namespace {

constexpr int32_t kChunkFrames = 1024;
// The length of FFmpeg's filter in frames of the lower one of both rates. Twice as much lets no frame depend on where the
// resampler started.
constexpr int64_t kFilterFrames = 32;

} // namespace

int64_t ScaleFrames(int64_t frames, int32_t source_rate, int32_t rate) {
    // Split, because the product of all three may not fit.
    const int64_t seconds = frames / source_rate;
    const int64_t rest = frames % source_rate;
    return seconds * rate + (rest * rate + source_rate - 1) / source_rate;
}

ResamplingDecoder::ResamplingDecoder(std::unique_ptr<Decoder> source, int32_t source_rate, int32_t rate, int32_t channels)
    : source_(std::move(source)), source_rate_(source_rate), rate_(rate), channels_(channels),
      source_period_(source_rate / std::gcd(source_rate, rate)), output_period_(rate / std::gcd(source_rate, rate)),
      chunk_(static_cast<size_t>(kChunkFrames) * static_cast<size_t>(channels)), dropped_(chunk_.size()) {}

MajAudioResult ResamplingDecoder::Create(std::unique_ptr<Decoder> source, int32_t source_rate, int32_t rate, int32_t channels,
                                         std::unique_ptr<Decoder>* decoder) {
    std::unique_ptr<ResamplingDecoder> created(
        new (std::nothrow) ResamplingDecoder(std::move(source), source_rate, rate, channels));
    if (!created) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    const MajAudioResult result = created->Start(0);
    if (result == MAJ_AUDIO_OK) {
        *decoder = std::move(created);
    }
    return result;
}

MajAudioResult ResamplingDecoder::Seek(int64_t frame) {
    // Far beyond any file, but still safe to calculate with.
    constexpr int64_t kLastFrame = int64_t { 1 } << 50;
    const MajAudioResult result = Start(std::clamp<int64_t>(frame, 0, kLastFrame));
    return result == MAJ_AUDIO_OK ? source_->Seek(std::max<int64_t>(0, source_position_)) : result;
}

// Restarts the filter some periods before a frame, and drops the output up to the frame.
MajAudioResult ResamplingDecoder::Start(int64_t frame) {
    AVChannelLayout layout {};
    GetFfmpeg()->av_channel_layout_default(&layout, channels_);
    SwrContext* created = nullptr;
    if (GetFfmpeg()->swr_alloc_set_opts2(&created, &layout, AV_SAMPLE_FMT_FLT, rate_, &layout, AV_SAMPLE_FMT_FLT, source_rate_, 0,
                                         nullptr) < 0) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    resampler_.reset(created);
    if (GetFfmpeg()->swr_init(created) < 0) {
        Log(MAJ_AUDIO_LOG_WARNING, "Cannot convert %d Hz to %d Hz", source_rate_, rate_);
        return MAJ_AUDIO_ERROR_NOT_SUPPORTED;
    }
    const int64_t filter = 2 * kFilterFrames * std::max(1, (source_rate_ + rate_ - 1) / rate_);
    const int64_t period = frame / output_period_ - (filter + source_period_ - 1) / source_period_;
    source_position_ = period * source_period_;
    source_length_ = -1;
    position_ = period * output_period_;
    first_frame_ = frame;
    return MAJ_AUDIO_OK;
}

int32_t ResamplingDecoder::Read(float* destination, int32_t frames) {
    while (position_ < first_frame_) {
        const int64_t wanted = std::min<int64_t>(first_frame_ - position_, kChunkFrames);
        const int32_t dropped = Pull(dropped_.data(), static_cast<int32_t>(wanted));
        if (dropped <= 0) {
            return dropped;
        }
    }
    int32_t written = 0;
    while (written < frames) {
        const int32_t count = Pull(destination + int64_t { written } * channels_, frames - written);
        if (count < 0) {
            return count;
        }
        if (count == 0) {
            break;
        }
        written += count;
    }
    return written;
}

// Returns at least one frame, zero at the end, or a negative MajAudioResult.
int32_t ResamplingDecoder::Pull(float* destination, int32_t frames) {
    auto* output = reinterpret_cast<uint8_t*>(destination);
    const auto* input = reinterpret_cast<const uint8_t*>(chunk_.data());
    for (;;) {
        const int64_t left = source_length_ < 0 ? frames : ScaleFrames(source_length_, source_rate_, rate_) - position_;
        if (left <= 0) {
            return 0;
        }
        // A pointer without frames asks for output from the frames that the resampler still holds.
        const int32_t wanted = static_cast<int32_t>(std::min<int64_t>(frames, left));
        const int32_t count = GetFfmpeg()->swr_convert(resampler_.get(), &output, wanted, &input, 0);
        if (count != 0) {
            position_ += std::max(count, 0);
            return count > 0 ? count : MAJ_AUDIO_ERROR_DECODE;
        }
        const MajAudioResult result = FillChunk();
        if (result != MAJ_AUDIO_OK) {
            return result;
        }
        if (GetFfmpeg()->swr_convert(resampler_.get(), &output, 0, &input, kChunkFrames) < 0) {
            return MAJ_AUDIO_ERROR_DECODE;
        }
    }
}

// Reads the next frames of the source, which has silence before its start and after its end.
MajAudioResult ResamplingDecoder::FillChunk() {
    const int64_t silence = std::clamp<int64_t>(-source_position_, 0, kChunkFrames);
    int32_t filled = static_cast<int32_t>(silence);
    std::fill_n(chunk_.begin(), static_cast<size_t>(silence * channels_), 0.0f);
    if (source_length_ < 0 && filled < kChunkFrames) {
        const int32_t count = source_->Read(chunk_.data() + silence * channels_, kChunkFrames - filled);
        if (count < 0) {
            return static_cast<MajAudioResult>(count);
        }
        filled += count;
        if (filled < kChunkFrames) {
            source_length_ = source_position_ + filled;
        }
    }
    std::fill(chunk_.begin() + static_cast<std::ptrdiff_t>(filled) * channels_, chunk_.end(), 0.0f);
    source_position_ += kChunkFrames;
    return MAJ_AUDIO_OK;
}

} // namespace maj_audio
