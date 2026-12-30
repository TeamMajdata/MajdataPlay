// Turns the source of a stream into blocks at the requested speed, and joins the passes of a loop.
#pragma once

#include <cstdint>
#include <deque>
#include <memory>

#include "channel_blocks.h"
#include "channel_source.h"
#include "tempo.h"

namespace maj_audio {

// Used by one thread at a time.
class BlockProducer {
public:
    // Without a stretcher the speed must stay 1.
    BlockProducer(std::unique_ptr<StreamSource> source, std::unique_ptr<TempoStretcher> stretcher);

    void Seek(int64_t frame);
    // Affects the audio that is produced from now on.
    void SetSpeed(double speed);
    void SetLoop(bool loop);
    // Returns whether the track is over, so that there is nothing to produce until a seek or a loop.
    bool finished() const { return finished_; }
    // The timeline frame at which the source stands.
    int64_t source_position() const { return source_->position(); }
    // Fills everything but the generation. May produce an empty block that only carries its flags.
    void Produce(AudioBlock* block);

private:
    // A range of the stretcher's input that is contiguous on the timeline.
    struct Segment {
        // The first frame, counted in the input of the stretcher and on the timeline.
        int64_t input;
        int64_t position;
    };

    static constexpr int32_t kInputFrames = 1024;

    // Handles the end of the track. Returns whether another pass follows.
    bool ContinueLoop();
    void ProduceDirect(AudioBlock* block);
    void BeginStretching();
    void FeedStretcher();
    void ProduceStretched(AudioBlock* block);
    bool stretcher_drained() const { return input_done_ && stretcher_->available() == 0; }

    const std::unique_ptr<StreamSource> source_;
    const std::unique_ptr<TempoStretcher> stretcher_;
    double speed_ = 1;
    bool loop_ = false;
    bool finished_ = false;

    bool stretching_ = false;
    // Differs from the requested speed while the stretcher plays what it still holds after the speed returned to 1.
    double stretcher_speed_ = 1;
    // The stretcher gets no more input, because the track is over or because the speed returned to 1.
    bool input_done_ = false;
    bool track_done_ = false;
    int64_t input_frames_ = 0;
    // The input frame that the next output frame will correspond to.
    double next_input_ = 0;
    std::deque<Segment> segments_;
    float input_[kInputFrames * kStereo];
};

} // namespace maj_audio
