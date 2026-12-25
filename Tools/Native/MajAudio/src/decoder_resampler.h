// Changes the sample rate of a decoder.
#pragma once

#include <cstdint>
#include <memory>
#include <vector>

#include "decoder.h"
#include "ffmpeg_library.h"

namespace maj_audio {

// The length of a number of frames at another sample rate, rounded up.
int64_t ScaleFrames(int64_t frames, int32_t source_rate, int32_t rate);

// The resampler starts at positions where the ratio of the rates comes out even, and with enough silence or audio from before the
// wanted position. A frame is therefore the same whether it is reached by reading or by a seek, and no frame is delayed.
class ResamplingDecoder : public Decoder {
public:
    static MajAudioResult Create(std::unique_ptr<Decoder> source, int32_t source_rate, int32_t rate, int32_t channels,
                                 std::unique_ptr<Decoder>* decoder);
    int32_t Read(float* destination, int32_t frames) override;
    MajAudioResult Seek(int64_t frame) override;

private:
    ResamplingDecoder(std::unique_ptr<Decoder> source, int32_t source_rate, int32_t rate, int32_t channels);
    MajAudioResult Start(int64_t frame);
    int32_t Pull(float* destination, int32_t frames);
    MajAudioResult FillChunk();

    const std::unique_ptr<Decoder> source_;
    const int32_t source_rate_;
    const int32_t rate_;
    const int32_t channels_;
    // This many frames of the source last exactly as long as this many frames of the output.
    const int64_t source_period_;
    const int64_t output_period_;
    ResamplerPointer resampler_;
    std::vector<float> chunk_;
    std::vector<float> dropped_;
    // The next frame of the source, negative in the silence before its start.
    int64_t source_position_ = 0;
    // The length of the source, known when it has ended.
    int64_t source_length_ = -1;
    int64_t position_ = 0;
    // The output before this frame only fills the filter.
    int64_t first_frame_ = 0;
};

} // namespace maj_audio
