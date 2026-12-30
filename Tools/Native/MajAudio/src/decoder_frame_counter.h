// Tells how many frames a codec returns for a packet, without decoding it.
#pragma once

#include <cstddef>
#include <cstdint>

#include "ffmpeg_library.h"
#include "maj_audio.h"

namespace maj_audio {

class FrameCounter {
public:
    // The packet length is the number of frames that the codec returned for a first packet. It counts for codecs whose packets
    // all have the same length.
    MajAudioResult Open(const AVCodecParameters& parameters, int32_t packet_length);
    // Call for every packet, in order. Zero when the packet is damaged.
    int32_t Count(const uint8_t* data, size_t size);

private:
    CodecParametersPointer parameters_;
    int32_t packet_length_ = 0;
    VorbisParserPointer vorbis_;
};

// PCM and the kinds of ADPCM whose blocks are independent of each other.
bool HasIndependentBlocks(AVCodecID codec);

// The codecs that this library was made and tested for. FFmpeg has many more, but each one has rules of its own for delays, packet
// lengths and seeks.
bool IsSupportedCodec(AVCodecID codec);

} // namespace maj_audio
