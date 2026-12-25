#include "channel_source.h"

#include <algorithm>
#include <cstring>
#include <utility>

#include "channel_memory.h"
#include "log.h"

namespace maj_audio {

StreamSource::StreamSource(std::unique_ptr<Decoder> decoder, int32_t decoder_channels, int32_t pre_roll, int64_t track_length,
                           bool seekable)
    : decoder_(std::move(decoder)), decoder_channels_(decoder_channels), pre_roll_(pre_roll),
      end_(track_length < 0 ? -1 : pre_roll + track_length), seekable_(seekable) {}

void StreamSource::Fail(MajAudioResult result) {
    if (!failed_) {
        Log(MAJ_AUDIO_LOG_ERROR, "[Stream] Decoding failed with %d at frame %lld", static_cast<int>(result),
            static_cast<long long>(position_));
    }
    failed_ = true;
}

void StreamSource::Seek(int64_t frame) {
    position_ = frame;
    const int64_t track_frame = std::max<int64_t>(frame - pre_roll_, 0);
    if (track_frame == decoder_position_) {
        return;
    }
    const MajAudioResult result = decoder_->Seek(track_frame);
    if (result != MAJ_AUDIO_OK) {
        Fail(result);
        return;
    }
    // Another part of a damaged file may be intact.
    failed_ = false;
    decoder_position_ = track_frame;
}

bool StreamSource::Rewind() {
    if (!seekable_ || end_ == pre_roll_) {
        return false;
    }
    Seek(pre_roll_);
    return !failed_;
}

int32_t StreamSource::Read(float* destination, int32_t frames, bool* at_end) {
    *at_end = false;
    if (position_ < pre_roll_) {
        const auto count = static_cast<int32_t>(std::min<int64_t>(frames, pre_roll_ - position_));
        std::memset(destination, 0, sizeof(float) * kStereo * static_cast<size_t>(count));
        position_ += count;
        return count;
    }
    const int64_t remaining = end_ < 0 ? frames : std::max<int64_t>(end_ - position_, 0);
    const auto wanted = static_cast<int32_t>(std::min<int64_t>(frames, remaining));
    int32_t count = 0;
    while (count < wanted && !failed_) {
        // After a short read, another one tells the end from a failure.
        const int32_t result = decoder_->Read(destination + decoder_channels_ * count, wanted - count);
        if (result < 0) {
            Fail(static_cast<MajAudioResult>(result));
        } else if (result == 0) {
            break;
        } else {
            count += result;
        }
    }
    if (decoder_channels_ == 1) {
        DuplicateMono(destination, count);
    }
    position_ += count;
    decoder_position_ += count;
    if (count < wanted && !failed_) {
        // This is the end, whatever length the file claims to have.
        end_ = position_;
    }
    *at_end = count < wanted || (end_ >= 0 && position_ >= end_);
    return count;
}

} // namespace maj_audio
