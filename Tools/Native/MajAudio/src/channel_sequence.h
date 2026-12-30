// A channel that plays clips at exact frames.
#pragma once

#include <memory>
#include <vector>

#include "channel_memory.h"

namespace maj_audio {

class SequenceChannel : public MemoryChannel {
public:
    // Validates the configuration, whose pre-roll was already converted to frames.
    static MajAudioResult Create(const MajAudioSequenceConfig& config, int32_t pre_roll, std::unique_ptr<Channel>* channel);

protected:
    void MixContent(float* destination, int64_t frame, int32_t frames, const GainRamp& gain, int32_t gain_offset) override;
    void SeekContent(int64_t frame) override;

private:
    struct Onset {
        int64_t start;
        int64_t end;
        float volume;
    };

    struct Part {
        SampleBuffer samples;
        // Sorted, and none of them overlaps the next one.
        std::vector<Onset> onsets;
        // The first onset that ends after the current frame.
        size_t cursor = 0;
    };

    SequenceChannel(std::vector<Part> parts, int32_t pre_roll, int64_t frame_count);
    static bool CopyClip(const MajAudioClip& clip, SampleBuffer* samples);
    static void ResolveOverlaps(Part* part, int64_t frame_count);

    std::vector<Part> parts_;
};

} // namespace maj_audio
