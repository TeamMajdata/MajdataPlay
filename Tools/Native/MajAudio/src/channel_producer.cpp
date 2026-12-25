#include "channel_producer.h"

#include <algorithm>
#include <cmath>
#include <utility>

namespace maj_audio {
namespace {

// Hides rounding when a predicted input frame is compared with the start of a segment.
constexpr double kSeamTolerance = 1e-3;

} // namespace

BlockProducer::BlockProducer(std::unique_ptr<StreamSource> source, std::unique_ptr<TempoStretcher> stretcher)
    : source_(std::move(source)), stretcher_(std::move(stretcher)) {}

void BlockProducer::Seek(int64_t frame) {
    source_->Seek(frame);
    stretching_ = false;
    finished_ = false;
}

void BlockProducer::SetSpeed(double speed) {
    if (!stretcher_ || speed == speed_) {
        return;
    }
    speed_ = speed;
    if (stretching_ && speed != 1) {
        stretcher_->SetSpeed(speed);
        stretcher_speed_ = speed;
    }
}

void BlockProducer::SetLoop(bool loop) {
    loop_ = loop;
    if (finished_) {
        finished_ = !ContinueLoop();
    }
}

bool BlockProducer::ContinueLoop() {
    return loop_ && source_->Rewind();
}

void BlockProducer::Produce(AudioBlock* block) {
    block->ends_pass = false;
    block->ends_stream = false;
    if (stretching_ && speed_ == 1 && !input_done_) {
        // What the stretcher still holds plays at the old speed; the source then goes on where it stopped reading.
        stretcher_->Finish();
        input_done_ = true;
    }
    if (stretching_ && !track_done_ && stretcher_drained()) {
        stretching_ = false;
    }
    if (!stretching_ && speed_ != 1) {
        BeginStretching();
    }
    if (stretching_) {
        ProduceStretched(block);
    } else {
        ProduceDirect(block);
    }
}

void BlockProducer::ProduceDirect(AudioBlock* block) {
    block->position = static_cast<double>(source_->position());
    block->step = 1;
    block->frames = source_->Read(block->samples, kBlockFrames, &block->ends_pass);
    block->end_position = static_cast<double>(source_->position());
    if (block->ends_pass) {
        finished_ = !ContinueLoop();
        block->ends_stream = finished_ && loop_;
    }
}

void BlockProducer::BeginStretching() {
    stretcher_->Reset();
    stretcher_->SetSpeed(speed_);
    stretcher_speed_ = speed_;
    stretching_ = true;
    input_done_ = false;
    track_done_ = false;
    input_frames_ = 0;
    next_input_ = 0;
    segments_.clear();
    segments_.push_back({ 0, source_->position() });
}

void BlockProducer::FeedStretcher() {
    while (!input_done_ && stretcher_->available() < kBlockFrames) {
        bool at_end = false;
        const int32_t frames = source_->Read(input_, std::clamp(stretcher_->wanted(), 1, kInputFrames), &at_end);
        if (frames > 0) {
            stretcher_->Write(input_, frames);
            input_frames_ += frames;
        }
        if (!at_end) {
            continue;
        }
        if (ContinueLoop()) {
            segments_.push_back({ input_frames_, source_->position() });
        } else {
            stretcher_->Finish();
            input_done_ = true;
            track_done_ = true;
        }
    }
}

void BlockProducer::ProduceStretched(AudioBlock* block) {
    FeedStretcher();
    while (segments_.size() > 1 && next_input_ >= static_cast<double>(segments_[1].input) - kSeamTolerance) {
        segments_.pop_front();
    }
    int32_t wanted = kBlockFrames;
    if (segments_.size() > 1) {
        // A block has one position and one step, so it must not reach beyond the seam of the loop.
        const double until_seam = std::ceil((static_cast<double>(segments_[1].input) - kSeamTolerance - next_input_) / stretcher_speed_);
        wanted = std::max(1, static_cast<int32_t>(std::min<double>(kBlockFrames, until_seam)));
    }
    double input = next_input_;
    block->frames = std::max(0, stretcher_->Read(block->samples, wanted, &input));
    next_input_ = input + block->frames * stretcher_speed_;
    const bool at_seam = segments_.size() > 1 && next_input_ >= static_cast<double>(segments_[1].input) - kSeamTolerance;
    const bool over = track_done_ && stretcher_drained();

    // The stretcher may stay a little behind or ahead at the edges of a segment, but the timeline has no frames there.
    const Segment& segment = segments_.front();
    const int64_t input_end = segments_.size() > 1 ? segments_[1].input : input_frames_;
    const auto start = static_cast<double>(segment.position);
    const double end = start + static_cast<double>(input_end - segment.input);
    block->position = std::clamp(start + input - static_cast<double>(segment.input), start, end);
    block->end_position = at_seam || over ? end : std::min(block->position + block->frames * stretcher_speed_, end);
    block->step = block->frames > 0 ? std::min(stretcher_speed_, (end - block->position) / block->frames) : stretcher_speed_;
    if (over) {
        // The loop may have been turned on after the stretcher had received its last input.
        stretching_ = false;
        finished_ = !ContinueLoop();
    }
    block->ends_pass = at_seam || over;
    block->ends_stream = finished_ && loop_;
}

} // namespace maj_audio
