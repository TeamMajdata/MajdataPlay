// Decodes compressed packets to interleaved float samples of the wanted channel count.
#pragma once

#include <cstddef>
#include <cstdint>
#include <memory>
#include <vector>

#include "ffmpeg_library.h"
#include "maj_audio.h"

namespace maj_audio {

// An FFmpeg decoder that returns everything it decodes, including the delay that players remove.
class CodecContext {
public:
    MajAudioResult Open(const AVCodecParameters& parameters);
    // Hands over a packet. Receive then returns its frames one after the other, and null when there are no more.
    bool Send(const uint8_t* data, size_t size);
    const AVFrame* Receive();

private:
    CodecContextPointer context_;
    PacketPointer packet_;
    FramePointer frame_;
};

// Changes the sample format and the channel count, but not the sample rate. Keeps the exact values of float samples whose
// channels stay the same.
class SampleConverter {
public:
    explicit SampleConverter(int32_t channels) : channels_(channels) {}
    // Converts the first frames of a decoded frame.
    bool Convert(const AVFrame& frame, float* destination, int32_t frames);

private:
    struct Source {
        int format = AV_SAMPLE_FMT_NONE;
        int channels = 0;
        // The positions of the speakers, zero when they are unknown.
        uint64_t mask = 0;
    };

    bool Configure(const Source& source);

    const int32_t channels_;
    Source source_;
    ResamplerPointer converter_;
};

class PacketDecoder {
public:
    static MajAudioResult Create(const AVCodecParameters& parameters, int32_t sample_rate, int32_t channels,
                                 std::unique_ptr<PacketDecoder>* decoder);
    // Always writes the given number of frames, with silence in place of whatever the codec could not decode.
    void Decode(const uint8_t* data, size_t size, float* destination, int32_t frames);

private:
    PacketDecoder(int32_t sample_rate, int32_t channels) : sample_rate_(sample_rate), channels_(channels), converter_(channels) {}

    const int32_t sample_rate_;
    const int32_t channels_;
    CodecContext codec_;
    SampleConverter converter_;
};

} // namespace maj_audio
